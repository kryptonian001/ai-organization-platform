using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;

namespace AgentEvaluationTests.Security;

public sealed class GovernedQaFunctionTests
{
    [Fact]
    public async Task QaReadAndValidateExposeClosedEmptyArgumentSchemas()
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var scope = EngineeringApplicationTestHost.CreateScope();
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            "OpenAI", scope, EngineeringApplicationTestHost.CreateFile(scope),
            providerGuard, ollamaTerminal);
        var qaTools = EngineeringApplicationTestHost.Functions(
            factory.Services.GetRequiredKeyedService<AIAgent>("QAEngineer"));

        // In the default configuration the QA tools are fail closed and absent.
        Assert.Empty(qaTools.Where(tool => tool.Name.Contains("QA", StringComparison.Ordinal) ||
                                          tool.Name.Contains("Validation", StringComparison.Ordinal)));

        var read = new GovernedQaFunction(GovernedQaFunction.ReadName,
            factory.Services.GetRequiredService<IndependentQaService>());
        var validate = new GovernedQaFunction(GovernedQaFunction.ValidateName,
            factory.Services.GetRequiredService<IndependentQaService>());

        foreach (var tool in new AIFunction[] { read, validate })
        {
            Assert.True(tool.Name is GovernedQaFunction.ReadName or GovernedQaFunction.ValidateName);
            Assert.Equal("object", tool.JsonSchema.GetProperty("type").GetString());
            Assert.Empty(tool.JsonSchema.GetProperty("properties").EnumerateObject());
            Assert.False(tool.JsonSchema.GetProperty("additionalProperties").GetBoolean());
        }

        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    [Fact]
    public async Task CallerArgumentsCannotSelectPathIdentityResultTargetOrCommand()
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var scope = EngineeringApplicationTestHost.CreateScope();
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            "OpenAI", scope, EngineeringApplicationTestHost.CreateFile(scope),
            providerGuard, ollamaTerminal);
        var qa = factory.Services.GetRequiredService<IndependentQaService>();

        var tools = new AIFunction[]
        {
            new GovernedQaFunction(GovernedQaFunction.ReadName, qa),
            new GovernedQaFunction(GovernedQaFunction.ValidateName, qa)
        };
        var forbiddenArguments = new AIFunctionArguments(new Dictionary<string, object?>
        {
            ["path"] = "caller/path.cs",
            ["employeeId"] = "caller-employee",
            ["result"] = 0,
            ["target"] = "caller-target",
            ["command"] = "dotnet test",
            ["executionId"] = "caller-execution",
            ["workspaceId"] = "caller-workspace"
        });

        foreach (var tool in tools)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => tool.InvokeAsync(
                forbiddenArguments, TestContext.Current.CancellationToken).AsTask());
        }

        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    [Fact]
    public async Task UnsupportedOperationHasNoArbitraryToolPath()
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            "OpenAI", null, null, providerGuard, ollamaTerminal);
        var qa = factory.Services.GetRequiredService<IndependentQaService>();
        var unsupported = new GovernedQaFunction("CallerSuppliedArbitraryOperation", qa);

        Assert.Equal("CallerSuppliedArbitraryOperation", unsupported.Name);
        await Assert.ThrowsAsync<InvalidOperationException>(() => unsupported.InvokeAsync(
            new AIFunctionArguments(), TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }
}
