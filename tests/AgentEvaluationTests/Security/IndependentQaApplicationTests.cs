using System.Collections.Immutable;
using System.Reflection;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Assessment;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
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

using Agents.WebAPI;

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
        var scope = EngineeringApplicationTestHost.CreateScope();
        var approvedScope = variant == "file-without-scope" ? null : scope;
        var file = variant switch
        {
            "scope-without-file" => null,
            "mismatched-scope" => EngineeringApplicationTestHost.CreateFile(
                EngineeringApplicationTestHost.CreateScope("synthetic-other-repository")),
            _ => EngineeringApplicationTestHost.CreateFile(scope)
        };
        await using var factory = CreateFactory(provider, providerGuard, ollama,
            approvedScope, file, new SyntheticCandidateTerminal(0));

        AssertQaTools(factory.Services, false);
        Assert.False(factory.Services.GetRequiredService<IndependentQaService>().IsConfigured);
        AssertNoDispatch(providerGuard, ollama);
    }

    [Theory]
    [InlineData("OpenAI", CriterionVerificationOutcome.Passed, WorkAssessmentDisposition.CriteriaSatisfied)]
    [InlineData("OpenAI", CriterionVerificationOutcome.Unverified, WorkAssessmentDisposition.Blocked)]
    [InlineData("Ollama", CriterionVerificationOutcome.Passed, WorkAssessmentDisposition.CriteriaSatisfied)]
    [InlineData("Ollama", CriterionVerificationOutcome.Unverified, WorkAssessmentDisposition.Blocked)]
    public async Task RealKeyedQaAgentsRunSyntheticValidationAndCtoConsumesEvidence(
        string provider,
        CriterionVerificationOutcome criterionOutcome,
        WorkAssessmentDisposition expectedDisposition)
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
            LocalOperatorAuthenticationHandler.OperatorSubject,
            AdvisoryExecutionPurpose.Delegation);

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
        lifecycle.StartAssignment(executionId, qaAssignment);

        terminal.Candidate = candidate;
        terminal.Criteria = lifecycle.GetWorkItem(executionId)!.Work.Assignments
            .SelectMany(assignment => assignment.AcceptanceCriteria.Select((text, index) =>
                new CriterionEvidence(assignment.AssignmentId, index, text,
                    criterionOutcome)))
            .ToImmutableArray();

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
            Assert.Equal(expectedDisposition, assessment.Disposition);
            Assert.Equal(qaAssignment, assessment.QaAssignmentId);
            Assert.Equal(evidence.ValidationInvocationId, assessment.ValidationInvocationId);
            Assert.Equal(evidence.Target, assessment.Target);
            Assert.Equal(expectedDisposition == WorkAssessmentDisposition.CriteriaSatisfied
                    ? "AllAcceptanceCriteriaSatisfied"
                    : "AcceptanceCriterionUnverified",
                assessment.Reason);

            var correlatedAudit = services.GetRequiredService<IToolAuditJournal>()
                .GetEntries()
                .Where(entry => entry.InvocationId == evidence.ValidationInvocationId)
                .ToArray();
            Assert.Equal(2, correlatedAudit.Length);
            Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed },
                correlatedAudit.Select(entry => entry.Outcome));
            Assert.All(correlatedAudit, entry =>
            {
                Assert.Equal(scope.OrganizationId, entry.OrganizationId);
                Assert.Equal(qa.Id, entry.EmployeeId);
                Assert.Equal("QAEngineer", entry.AgentKey);
                Assert.Equal(executionId, entry.ExecutionId);
                Assert.Equal(qaAssignment, entry.AssignmentId);
                Assert.Equal(scope.QaWorkspaceId, entry.ResourceId);
                Assert.Equal(WorkspaceCheckOperation.RunIndependentValidation.ToString(), entry.ToolName);
                Assert.Equal(WorkspaceExecutionAuthorization.PolicyVersion, entry.PolicyVersion);
            });
        }

        Assert.Equal(1, terminal.Calls);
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

    private static WebApplicationFactory<Program> CreateFactory(
        string provider,
        ExternalProviderRequestGuard providerGuard,
        SyntheticOllamaTerminalHandler ollama,
        PilotResourceScope? scope,
        ApprovedEngineeringFile? file,
        ICandidateValidationTerminal? terminal)
    {
        WebApplicationFactory<Program> factory;
        if (provider == "Ollama")
        {
            factory = OllamaTestHost.Create("Development", OllamaTestHost.LocalSettings(), ollama);
        }
        else
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                SyntheticIntegrationTestHost.Configure(builder, "Development", settings, providerGuard));
        }

        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            EngineeringApplicationTestHost.ConfigureApprovedSources(services, scope, file);
            services.RemoveAll<ICandidateValidationTerminal>();
            if (terminal is not null)
            {
                services.AddSingleton<ICandidateValidationTerminal>(terminal);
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
            Assert.Equal(candidate, plan.Candidate);
            Assert.Equal(
                Criteria.Select(criterion => criterion with { Outcome = CriterionVerificationOutcome.Unverified }).ToArray(),
                plan.RequiredCriteria.ToArray());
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
