using AgentEvaluationTests.Infrastructure;
using AI.Ollama;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Application.Interfaces.Assessment;
using Organization.Application.Security;
using Organization.Application.Services.Assessment;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Assessment;

public sealed class WorkAssessmentApplicationTests
{
    private const string BaseRevision = "0123456789abcdef0123456789abcdef01234567";
    //updates
    [Fact]
    public async Task OpenAiCompositionResolvesAssessmentWithoutScopeReaderEndpointOrProviderCalls()
    {
        using var requestGuard = new ExternalProviderRequestGuard();
        await using var factory = new FinancialWebApplicationFactory
        {
            RequestGuard = requestGuard
        };
        var services = factory.Services;

        AssertDefaultAssessmentComposition(services);
        var clients = new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" }
            .Select(role => services.GetRequiredKeyedService<IChatClient>(role));
        foreach (var client in clients)
        {
            var mock = Mock.Get(client);
            mock.Setup(x => x.Dispose());
            Assert.Empty(mock.Invocations);
        }

        Assert.Equal(0, requestGuard.RequestCount);
    }

    [Fact]
    public async Task OllamaCompositionResolvesAssessmentWithoutScopeReaderEndpointOrProviderCalls()
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development",
            OllamaTestHost.LocalSettings(),
            terminal);
        var services = factory.Services;

        OllamaTestHost.RequireSyntheticClients(services, terminal);
        AssertDefaultAssessmentComposition(services);
        Assert.Equal(0, terminal.SendCount);
    }

    private static void AssertDefaultAssessmentComposition(
        IServiceProvider services)
    {
        var assessment = services.GetRequiredService<WorkAssessmentService>();
        Assert.IsType<WorkAssessmentService>(assessment);
        Assert.Null(services.GetService<IIndependentQaEvidenceReader>());
        Assert.Null(services.GetRequiredService<ApprovedPilotResources>().Scope);

        var target = new HumanApprovalTarget(
            HumanApprovalTarget.ReleaseHandoffAction,
            "synthetic-organization",
            Guid.Parse("00000000-0000-0000-0000-000000000100"),
            "synthetic-repository",
            BaseRevision,
            "abcdef0123456789abcdef0123456789abcdef01",
            new string('a', 64));
        var result = assessment.Assess(target);

        Assert.Equal(WorkAssessmentDisposition.Blocked, result.Disposition);
        Assert.Equal("AssessmentResourceAuthorityUnavailable", result.Reason);
        Assert.DoesNotContain(
            services.GetRequiredService<EndpointDataSource>().Endpoints
                .OfType<RouteEndpoint>(),
            endpoint => endpoint.RoutePattern.RawText?.Contains(
                "assessment",
                StringComparison.OrdinalIgnoreCase) == true);
    }
}
