using System.Net;
using System.Text;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using AI.OpenAI.Transport;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Security;
using Organization.Contracts.Security;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class ProviderRequestPolicyTransportTests
{
    [Theory]
    [InlineData("OpenAI", "gpt-6-luna", "Standard", 2049, 120)]
    [InlineData("OpenAI", "unauthorized-model", "Standard", 2048, 120)]
    [InlineData("OpenAI", "gpt-6-luna", "Fast", 2048, 120)]
    [InlineData("Unauthorized", "gpt-6-luna", "Standard", 2048, 120)]
    [InlineData("OpenAI", "gpt-6-luna", "Standard", 2048, 121)]
    public async Task POLICY_GATE_001_ExpandedAuthorizationIsRejected(
        string provider,
        string model,
        string tier,
        int maximumOutputTokens,
        int lifetimeSeconds)
    {
        var now = TimeProvider.System.GetUtcNow();

        var authorization = new ProviderRequestAuthorization(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "SRE",
            provider,
            model,
            tier,
            maximumOutputTokens,
            false,
            now,
            now.AddSeconds(lifetimeSeconds),
            now);

        var context =
            new Mock<IProviderRequestAuthorizationContext>();

        context.SetupGet(x => x.Current)
            .Returns(authorization);

        context.Setup(x =>
                x.TryConsume(authorization.RequestId))
            .Returns(true);

        var terminal = new RecordingTerminalHandler();

        using var client = new HttpClient(
            new OpenAIRequestGateHandler(
                context.Object,
                new OpenAIRequestValidator(),
                terminal,
                SyntheticRequestPolicy.CreateEvaluator(),
                SyntheticRequestPolicy.CreateInputBoundEvaluator(),
                SyntheticGateReservationService.Create().Object,
                new Agents.Runtime.Context.UsageExecutionContext()));

        using var request = CreateRequest(
            model,
            maximumOutputTokens);

        await Assert.ThrowsAsync<
            ProviderRequestRejectedException>(
                () => client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.RequestCount);

        context.Verify(
            x => x.TryConsume(It.IsAny<Guid>()),
            Times.Never);
    }

    [Fact]
    public async Task POLICY_GATE_002_ApprovedAuthorizationIsForwarded()
    {
        var now = TimeProvider.System.GetUtcNow();

        var authorization = new ProviderRequestAuthorization(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            1024,
            false,
            now,
            now.AddMinutes(1),
            now);

        var context =
            new Mock<IProviderRequestAuthorizationContext>();

        context.SetupGet(x => x.Current)
            .Returns(authorization);

        context.Setup(x =>
                x.TryConsume(authorization.RequestId))
            .Returns(true);

        var terminal = new RecordingTerminalHandler();

        using var client = new HttpClient(
            new OpenAIRequestGateHandler(
                context.Object,
                new OpenAIRequestValidator(),
                terminal,
                SyntheticRequestPolicy.CreateEvaluator(),
                SyntheticRequestPolicy.CreateInputBoundEvaluator(),
                SyntheticGateReservationService.Create().Object,
                new Agents.Runtime.Context.UsageExecutionContext()));

        using var request = CreateRequest(
            authorization.Model,
            authorization.MaximumOutputTokens);

        using var response = await client.SendAsync(
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, terminal.RequestCount);

        context.Verify(
            x => x.TryConsume(It.IsAny<Guid>()),
            Times.Never);
    }

    private static HttpRequestMessage CreateRequest(
        string model,
        int maximumOutputTokens)
    {
        var payload = JsonSerializer.Serialize(new
        {
            model,
            service_tier = "default",
            reasoning_effort = "none",
            max_completion_tokens = maximumOutputTokens,
            stream = false,
            messages = new[]
            {
                new
                {
                    role = "user",
                    content = "Synthetic policy test."
                }
            }
        });

        return new HttpRequestMessage(
            HttpMethod.Post,
            "https://api.openai.com/v1/chat/completions")
        {
            Content = new StringContent(
                payload,
                Encoding.UTF8,
                "application/json")
        };
    }

    private sealed class RecordingTerminalHandler
        : HttpMessageHandler
    {
        private int _requestCount;

        public int RequestCount =>
            Volatile.Read(ref _requestCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}")
                });
        }
    }
}