using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class GovernedEngineeringFunctionTests
{
    [Fact]
    public async Task ReadAndApplySchemasExposeOnlyTheirGovernedArguments()
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            "OpenAI",
            EngineeringApplicationTestHost.CreateScope(),
            EngineeringApplicationTestHost.CreateFile(
                EngineeringApplicationTestHost.CreateScope()),
            providerGuard,
            ollamaTerminal);
        var tools = EngineeringApplicationTestHost.Functions(
            factory.Services.GetRequiredKeyedService<AIAgent>("SoftwareEngineer"));
        var read = Assert.Single(tools, function => function.Name == "ReadApprovedEngineeringFile");
        var apply = Assert.Single(tools, function => function.Name == "ApplyIsolatedRemediation");

        var readSchema = read.JsonSchema;
        Assert.Equal("object", readSchema.GetProperty("type").GetString());
        Assert.Empty(readSchema.GetProperty("properties").EnumerateObject());
        Assert.False(readSchema.GetProperty("additionalProperties").GetBoolean());

        var applySchema = apply.JsonSchema;
        Assert.Equal(
            new[] { "expectedBaseSha256", "oldText", "newText" },
            applySchema.GetProperty("properties").EnumerateObject()
                .Select(property => property.Name));
        Assert.Equal(
            new[] { "expectedBaseSha256", "oldText", "newText" },
            applySchema.GetProperty("required").EnumerateArray()
                .Select(property => property.GetString()));
        Assert.False(applySchema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    [Fact]
    public async Task ReadRejectsCallerSelectedTargetsAndApplyRejectsMalformedArguments()
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var scope = EngineeringApplicationTestHost.CreateScope();
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            "OpenAI",
            scope,
            EngineeringApplicationTestHost.CreateFile(scope),
            providerGuard,
            ollamaTerminal);
        var services = factory.Services;
        var tools = EngineeringApplicationTestHost.Functions(
            services.GetRequiredKeyedService<AIAgent>("SoftwareEngineer"));
        var read = Assert.Single(tools, function => function.Name == "ReadApprovedEngineeringFile");
        var apply = Assert.Single(tools, function => function.Name == "ApplyIsolatedRemediation");

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await read.InvokeAsync(
            new AIFunctionArguments(new Dictionary<string, object?>
            {
                ["repositoryId"] = "caller-repository",
                ["workspaceId"] = "caller-workspace",
                ["path"] = "caller/path.cs",
                ["employeeId"] = "caller-employee"
            }),
            TestContext.Current.CancellationToken));

        var invalidArguments = new[]
        {
            new AIFunctionArguments(new Dictionary<string, object?>
            {
                ["expectedBaseSha256"] = "synthetic-hash",
                ["oldText"] = "old",
                ["newText"] = "new",
                ["path"] = "caller/path.cs"
            }),
            new AIFunctionArguments(new Dictionary<string, object?>
            {
                ["expectedBaseSha256"] = "synthetic-hash",
                ["oldText"] = "old"
            }),
            new AIFunctionArguments(new Dictionary<string, object?>
            {
                ["expectedBaseSha256"] = 42,
                ["oldText"] = "old",
                ["newText"] = "new"
            })
        };

        foreach (var arguments in invalidArguments)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await apply.InvokeAsync(
                arguments,
                TestContext.Current.CancellationToken));
        }

        Assert.Null(services.GetRequiredService<EngineeringWorkspaceService>()
            .FindCandidate(Guid.Empty));
        var entries = services.GetRequiredService<IToolAuditJournal>().GetEntries();
        Assert.Equal(4, entries.Count);
        Assert.All(entries, entry => Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome));
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    [Fact]
    public async Task SuccessfulInvocationReturnsGenuineCandidateAndCorrelatedEvidence()
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var scope = EngineeringApplicationTestHost.CreateScope();
        var approvedFile = EngineeringApplicationTestHost.CreateFile(scope);
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            "OpenAI", scope, approvedFile, providerGuard, ollamaTerminal);
        var services = factory.Services;
        var executionId = Guid.Parse("e1000000-0000-0000-0000-000000000001");
        var assignmentId = Guid.Parse("e2000000-0000-0000-0000-000000000002");
        var origin = EngineeringApplicationTestHost.StartAssignment(
            services, scope, "SoftwareEngineer", executionId, assignmentId);
        var usage = services.GetRequiredService<UsageExecutionContext>();
        var agent = services.GetRequiredKeyedService<AIAgent>("SoftwareEngineer");
        var tools = EngineeringApplicationTestHost.Functions(agent);
        var read = Assert.Single(tools, function => function.Name == "ReadApprovedEngineeringFile");
        var apply = Assert.Single(tools, function => function.Name == "ApplyIsolatedRemediation");

        using (usage.BeginAdvisoryScope(executionId, origin))
        using (usage.BeginScope(executionId, assignmentId))
        {
            var readResult = Assert.IsType<EngineeringFileView>(await read.InvokeAsync(
                new AIFunctionArguments(),
                TestContext.Current.CancellationToken));
            Assert.Equal(scope.RepositoryId, readResult.RepositoryId);
            Assert.Equal(scope.RepositoryRevision, readResult.BaseRevision);
            Assert.Equal(approvedFile.RelativePath, readResult.RelativePath);
            Assert.Equal(approvedFile.Content, readResult.Content);

            var candidate = Assert.IsType<EngineeringCandidate>(await apply.InvokeAsync(
                new AIFunctionArguments(new Dictionary<string, object?>
                {
                    ["expectedBaseSha256"] = readResult.ContentSha256,
                    ["oldText"] = "old",
                    ["newText"] = "new"
                }),
                TestContext.Current.CancellationToken));

            Assert.Equal(executionId, candidate.Data.ExecutionId);
            Assert.Equal(assignmentId, candidate.Data.AssignmentId);
            Assert.Equal("synthetic-employee-software", candidate.Data.EmployeeId);
            Assert.Equal(scope.OrganizationId, candidate.Data.OrganizationId);
            Assert.Equal(scope.RepositoryId, candidate.Data.RepositoryId);
            Assert.Equal(scope.EngineerWorkspaceId, candidate.Data.WorkspaceId);
            Assert.Equal(scope.RepositoryRevision, candidate.Data.BaseRevision);
            Assert.Equal(approvedFile.RelativePath, candidate.Data.RelativePath);
            Assert.Equal(approvedFile.Content.Replace("old", "new", StringComparison.Ordinal),
                candidate.Data.CandidateContent);
            Assert.Equal(IndependentHash(candidate.Data.CandidateContent), candidate.Data.AfterSha256);
            Assert.Equal(IndependentEvidenceHash(candidate.Data), candidate.EvidenceSha256);

            var entries = services.GetRequiredService<IToolAuditJournal>().GetEntries();
            Assert.Equal(4, entries.Count);
            for (var index = 0; index < entries.Count; index += 2)
            {
                Assert.Equal(ToolAuditOutcome.Authorized, entries[index].Outcome);
                Assert.Equal(ToolAuditOutcome.Completed, entries[index + 1].Outcome);
                Assert.Equal(entries[index].InvocationId, entries[index + 1].InvocationId);
                Assert.Equal(scope.OrganizationId, entries[index].OrganizationId);
                Assert.Equal("synthetic-employee-software", entries[index].EmployeeId);
                Assert.Equal("SoftwareEngineer", entries[index].AgentKey);
                Assert.Equal(executionId, entries[index].ExecutionId);
                Assert.Equal(assignmentId, entries[index].AssignmentId);
            }

            Assert.Equal(scope.RepositoryId, entries[0].ResourceId);
            Assert.Equal(scope.EngineerWorkspaceId, entries[2].ResourceId);
            Assert.Equal(candidate.Data.InvocationId, entries[2].InvocationId);
        }

        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    private static string IndependentHash(string content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))
            .ToLowerInvariant();

    private static string IndependentEvidenceHash(EngineeringCandidateData data) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)))
            .ToLowerInvariant();
}
