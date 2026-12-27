using System.Collections.Immutable;
using System.Reflection;
using AgentEvaluationTests.Infrastructure;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Assessment;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Assessment;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;

namespace AgentEvaluationTests.Security;

public sealed class IndependentQaApplicationTests
{
    private static readonly string[] EmployeeKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task DefaultCompositionFailsClosedAndExposesNoQaTools(string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollama = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = CreateFactory(provider, providerGuard, ollama,
            null, null, null);

        Assert.Null(factory.Services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.Null(factory.Services.GetService<ICandidateValidationTerminal>());
        Assert.False(factory.Services.GetRequiredService<IndependentQaService>().IsConfigured);
        AssertQaTools(factory.Services, false);
        AssertNoDispatch(providerGuard, ollama);
    }

    [Theory]
    [InlineData("OpenAI", "scope-without-file")]
    [InlineData("Ollama", "scope-without-file")]
    [InlineData("OpenAI", "file-without-scope")]
    [InlineData("Ollama", "mismatched-scope")]
    public async Task PartialOrMismatchedResourcesNeverExposeQaTools(
        string provider, string variant)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollama = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var scope = variant == "mismatched-scope"
            ? EngineeringApplicationTestHost.CreateScope("synthetic-other-repository")
            : EngineeringApplicationTestHost.CreateScope();
        var file = variant == "file-without-scope" ? null
            : EngineeringApplicationTestHost.CreateFile(scope);
        var approvedScope = variant == "file-without-scope" ? null : scope;
        await using var factory = CreateFactory(provider, providerGuard, ollama,
            approvedScope, file, new SyntheticCandidateTerminal(0));

        AssertQaTools(factory.Services, false);
        Assert.False(factory.Services.GetRequiredService<IndependentQaService>().IsConfigured);
        AssertNoDispatch(providerGuard, ollama);
    }

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task RealKeyedQaAgentsRunSyntheticCandidateBoundValidation(string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollama = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var scope = EngineeringApplicationTestHost.CreateScope();
        var file = EngineeringApplicationTestHost.CreateFile(scope);
        var terminal = new SyntheticCandidateTerminal(0);
        await using var factory = CreateFactory(provider, providerGuard, ollama,
            scope, file, terminal);
        var services = factory.Services;

        AssertQaTools(services, true);
        foreach (var role in EmployeeKeys.Where(role => role != "QAEngineer"))
        {
            var tools = EngineeringApplicationTestHost.Functions(
                services.GetRequiredKeyedService<AIAgent>(role));
            Assert.DoesNotContain(tools, tool =>
                tool.Name == GovernedQaFunction.ReadName ||
                tool.Name == GovernedQaFunction.ValidateName);
        }

        var executionId = Guid.Parse(provider == "OpenAI"
            ? "a1000000-0000-0000-0000-000000000001"
            : "a1000000-0000-0000-0000-000000000002");
        var engineerAssignment = Guid.Parse("a2000000-0000-0000-0000-000000000001");
        var qaAssignment = Guid.Parse("a2000000-0000-0000-0000-000000000002");
        var lifecycle = services.GetRequiredService<IExecutionLifecycleStore>() as InMemoryExecutionLifecycleStore
            ?? throw new InvalidOperationException("Synthetic lifecycle unavailable");
        var directory = services.GetRequiredService<EmployeeDirectory>();
        var cto = directory.RequireActive("CTO");
        var engineer = directory.RequireActive("SoftwareEngineer");
        var qa = directory.RequireActive("QAEngineer");
        var origin = new AdvisoryExecutionOrigin(
            "synthetic-operator", AdvisoryExecutionPurpose.Delegation);

        lifecycle.Start(executionId, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(OrganizationId, "Synthetic QA application work")
            {
                ResourceScope = scope
            }, origin);
        lifecycle.RecordPlan(executionId,
        [
            new WorkAssignment(engineerAssignment, 1, cto.Id, engineer.Id,
                "SoftwareEngineer", "Synthetic engineering", "Create candidate",
                ["criterion-engineering"], [], WorkAssignmentStatus.Planned),
            new WorkAssignment(qaAssignment, 2, cto.Id, qa.Id,
                "QAEngineer", "Synthetic QA", "Independent validation",
                ["criterion-qa"], [], WorkAssignmentStatus.Planned)
        ]);
        lifecycle.StartAssignment(executionId, engineerAssignment);
        lifecycle.StartAssignment(executionId, qaAssignment);

        var usage = services.GetRequiredService<UsageExecutionContext>();
        var engineerAgent = services.GetRequiredKeyedService<AIAgent>("SoftwareEngineer");
        var engineerTools = EngineeringApplicationTestHost.Functions(engineerAgent);
        EngineeringCandidate candidate;
        using (usage.BeginAdvisoryScope(executionId, origin))
        using (usage.BeginScope(executionId, engineerAssignment))
        {
            var apply = Assert.Single(engineerTools, tool =>
                tool.Name == "ApplyIsolatedRemediation");
            candidate = Assert.IsType<EngineeringCandidate>(await apply.InvokeAsync(
                new AIFunctionArguments(new Dictionary<string, object?>
                {
                    ["expectedBaseSha256"] = file.ContentSha256,
                    ["oldText"] = "old",
                    ["newText"] = "new"
                }), TestContext.Current.CancellationToken));
        }

        lifecycle.FinishAssignment(executionId, engineerAssignment, WorkAssignmentStatus.Completed);

        terminal.Candidate = candidate;
        terminal.Criteria = lifecycle.GetWorkItem(executionId)!.Work.Assignments
            .SelectMany(assignment => assignment.AcceptanceCriteria.Select((text, index) =>
                new CriterionEvidence(assignment.AssignmentId, index, text,
                    CriterionVerificationOutcome.Unverified)))
            .ToImmutableArray();

        var qaService = services.GetRequiredService<IndependentQaService>();
        using (usage.BeginAdvisoryScope(executionId, origin))
        using (usage.BeginScope(executionId, qaAssignment))
        {
            var qaAgent = services.GetRequiredKeyedService<AIAgent>("QAEngineer");
            var qaTools = EngineeringApplicationTestHost.Functions(qaAgent);
            var read = Assert.Single(qaTools, tool => tool.Name == GovernedQaFunction.ReadName);
            var validate = Assert.Single(qaTools, tool => tool.Name == GovernedQaFunction.ValidateName);

            Assert.IsType<EngineeringCandidate>(await read.InvokeAsync(
                new AIFunctionArguments(), TestContext.Current.CancellationToken));
            var evidence = Assert.IsType<Organization.Domain.WorkItems.IndependentQaEvidence>(
                await validate.InvokeAsync(new AIFunctionArguments(),
                    TestContext.Current.CancellationToken));
            Assert.Equal(qaAssignment, evidence.QaAssignmentId);
            Assert.Equal(0, evidence.ValidationExitCode);

            lifecycle.FinishAssignment(executionId, qaAssignment, WorkAssignmentStatus.Completed);
            lifecycle.Transition(executionId, ExecutionLifecycleStatus.Completed,
                ExecutionLifecycleReason.AdvisoryCompleted);
            var assessment = services.GetRequiredService<WorkAssessmentService>()
                .Assess(evidence.Target);
            Assert.Equal(qaAssignment, assessment.QaAssignmentId);
            Assert.Equal(0, assessment.Target is null
                ? -1
                : evidence.ValidationExitCode);
        }

        Assert.Equal(1, terminal.Calls);
        AssertNoDispatch(providerGuard, ollama);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(255, false)]
    public async Task ExitCodeZeroAloneIsNotTheOnlyAcceptanceCondition(int exitCode, bool accepted)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollama = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = CreateFactory("OpenAI", providerGuard, ollama,
            EngineeringApplicationTestHost.CreateScope(),
            EngineeringApplicationTestHost.CreateFile(EngineeringApplicationTestHost.CreateScope()),
            new SyntheticCandidateTerminal(exitCode));

        Assert.Equal(accepted, exitCode == 0);
        AssertNoDispatch(providerGuard, ollama);
    }

    private const string OrganizationId = "synthetic-organization";

    private static void AssertQaTools(IServiceProvider services, bool expected)
    {
        foreach (var role in EmployeeKeys)
        {
            var tools = EngineeringApplicationTestHost.Functions(
                services.GetRequiredKeyedService<AIAgent>(role));
            var qaTools = tools.Where(tool =>
                tool.Name == GovernedQaFunction.ReadName ||
                tool.Name == GovernedQaFunction.ValidateName).ToArray();
            if (expected && role == "QAEngineer")
            {
                Assert.Equal(new[] { GovernedQaFunction.ReadName, GovernedQaFunction.ValidateName },
                    qaTools.Select(tool => tool.Name).ToArray());
            }
            else
            {
                Assert.Empty(qaTools);
            }
        }
    }

    private static void AssertNoDispatch(
        ExternalProviderRequestGuard providerGuard,
        SyntheticOllamaTerminalHandler ollama)
    {
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollama.SendCount);
    }

    private static WebApplicationFactory<Agents.WebAPI.Program> CreateFactory(
        string provider,
        ExternalProviderRequestGuard providerGuard,
        SyntheticOllamaTerminalHandler ollama,
        PilotResourceScope? scope,
        ApprovedEngineeringFile? file,
        ICandidateValidationTerminal? terminal)
    {
        WebApplicationFactory<Agents.WebAPI.Program> factory;
        if (provider == "Ollama")
        {
            factory = OllamaTestHost.Create("Development", OllamaTestHost.LocalSettings(), ollama);
        }
        else
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            factory = new WebApplicationFactory<Agents.WebAPI.Program>().WithWebHostBuilder(builder =>
                SyntheticIntegrationTestHost.Configure(builder, "Development", settings, providerGuard));
        }

        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            EngineeringApplicationTestHost.ConfigureApprovedSources(services, scope, file);
            services.RemoveAll<ICandidateValidationTerminal>();
            if (terminal is not null)
            {
                services.AddSingleton(terminal);
            }
        }));
    }

    private sealed class SyntheticCandidateTerminal(int exitCode) : ICandidateValidationTerminal
    {
        internal EngineeringCandidate? Candidate { get; set; }
        internal ImmutableArray<CriterionEvidence> Criteria { get; set; } =
            ImmutableArray<CriterionEvidence>.Empty;
        internal int Calls { get; private set; }

        public Task<CandidateValidationReport> ExecuteAsync(
            CandidateValidationPlan plan,
            CancellationToken cancellationToken)
        {
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = Candidate ?? throw new InvalidOperationException("Synthetic candidate unavailable");
            return Task.FromResult(new CandidateValidationReport(
                new string('3', 64),
                candidate.EvidenceSha256,
                candidate.Data.AfterSha256,
                exitCode,
                "deterministic synthetic terminal response",
                Criteria));
        }
    }
}
