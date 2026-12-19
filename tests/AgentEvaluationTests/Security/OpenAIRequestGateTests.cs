using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using AI.OpenAI.Transport;
using Organization.Application.Exceptions;
using Organization.Contracts.Security;
using System.Net;
using System.Text;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class OpenAIRequestGateTests
{
    private const string Endpoint =
        "https://api.openai.com/v1/chat/completions";

    private const string ValidPayload = """
        {
          "model": "gpt-6-luna",
          "messages": [
            {"role": "user", "content": "Synthetic request"}
          ],
          "service_tier": "default",
          "reasoning_effort": "none",
          "max_completion_tokens": 2048
        }
        """;

    private static ProviderRequestAuthorization Authorization(
        bool streaming = false)
    {
        var now = DateTimeOffset.UtcNow;

        return new ProviderRequestAuthorization(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            2048,
            streaming,
            now,
            now.AddMinutes(2),
            now);
    }

    private static HttpRequestMessage Request(
        string payload = ValidPayload,
        string endpoint = Endpoint,
        HttpMethod? method = null)
    {
        return new HttpRequestMessage(
            method ?? HttpMethod.Post,
            endpoint)
        {
            Content = new StringContent(
                payload,
                Encoding.UTF8,
                "application/json")
        };
    }

    private static HttpClient CreateClient(
        ProviderRequestAuthorizationContext context,
        RecordingHandler handler)
    {
        return new HttpClient(
            new OpenAIRequestGateHandler(
                context,
                new OpenAIRequestValidator(),
                handler,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System), SyntheticRequestPolicy.CreateInputBoundEvaluator(),
                SyntheticGateReservationService.Create(context).Object,
                new UsageExecutionContext()));
    }

    [Fact]
    public async Task GATE_009_ValidPayloadIsTransmittedUnchanged()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        using var scope =
            context.BeginScope(Authorization());

        using var request = Request();

        using var response = await client.SendAsync(
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);

        Assert.Equal(
            Encoding.UTF8.GetBytes(ValidPayload),
            handler.Payload);
    }

    [Fact]
    public async Task GATE_010_MissingAuthorizationProducesZeroSends()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);
        using var request = Request();

        var exception = await Assert.ThrowsAsync<
            ProviderRequestRejectedException>(
                () => client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken));

        Assert.Equal(
            "Missing or unavailable request authorization.",
            exception.Reason);
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData("http://api.openai.com/v1/chat/completions")]
    [InlineData("https://example.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/responses")]
    [InlineData("https://api.openai.com:444/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/chat/completions?x=1")]
    public async Task GATE_011_UnauthorizedDestinationIsRejected(
        string endpoint)
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);
        using var scope =
            context.BeginScope(Authorization());

        using var request = Request(endpoint: endpoint);

        var exception = await Assert.ThrowsAsync<
            ProviderRequestRejectedException>(
                () => client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken));

        Assert.Equal("Unauthorized provider destination.", exception.Reason);
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task GATE_012_UnauthorizedMethodIsRejected(
        string method)
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);
        using var scope =
            context.BeginScope(Authorization());

        using var request = Request(
            method: new HttpMethod(method));

        var exception = await Assert.ThrowsAsync<
            ProviderRequestRejectedException>(
                () => client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken));

        Assert.Equal("Unauthorized HTTP method.", exception.Reason);
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData("\"gpt-6-luna\"", "\"unauthorized-model\"")]
    [InlineData("\"default\"", "\"priority\"")]
    [InlineData("\"none\"", "\"high\"")]
    [InlineData("2048", "2049")]
    [InlineData("2048", "0")]
    [InlineData("2048", "1024")]
    [InlineData("2048", "null")]
    public async Task GATE_013_UnauthorizedPayloadIsRejected(
        string original,
        string replacement)
    {
        var payload = ValidPayload.Replace(
            original,
            replacement,
            StringComparison.Ordinal);
        var expectedReason = original switch
        {
            "\"gpt-6-luna\"" => "Unauthorized model.",
            "\"default\"" => "Unauthorized service tier.",
            "\"none\"" => "Unauthorized reasoning effort.",
            _ => "Unauthorized output-token limit."
        };

        await AssertRejectedPayload(payload, expectedReason);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{}")]
    public async Task GATE_014_MalformedOrIncompleteJsonIsRejected(
        string payload)
    {
        var expectedReason = payload switch
        {
            "{" => "Malformed request JSON.",
            "[]" => "Invalid request object.",
            _ => "Unauthorized model."
        };

        await AssertRejectedPayload(payload, expectedReason);
    }

    [Fact]
    public async Task GATE_015_DuplicateModelIsRejected()
    {
        var payload = ValidPayload.Replace(
            "\"model\":",
            "\"model\":\"unauthorized-model\",\"model\":",
            StringComparison.Ordinal);

        await AssertRejectedPayload(payload, "Duplicate JSON property.");
    }

    [Fact]
    public async Task GATE_016_MultipleCompletionsAreRejected()
    {
        var payload = ValidPayload.Insert(
            ValidPayload.IndexOf('{') + 1,
            "\"n\":2,");

        await AssertRejectedPayload(payload, "Unsupported request property.");
    }

    [Fact]
    public async Task GATE_017_MissingOutputLimitIsRejected()
    {
        var payload = ValidPayload.Replace(
            "\"reasoning_effort\": \"none\",",
            "\"reasoning_effort\": \"none\"",
            StringComparison.Ordinal)
            .Replace(
                "\"max_completion_tokens\": 2048",
                "",
                StringComparison.Ordinal);

        await AssertRejectedPayload(payload, "Unauthorized output-token limit.");
    }

    [Fact]
    public async Task GATE_018_ValidStreamingRequestIsAllowed()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        using var scope =
            context.BeginScope(
                Authorization(streaming: true));

        var payload = ValidPayload.Insert(
            ValidPayload.IndexOf('{') + 1,
            "\"stream\":true,");

        using var request = Request(payload);

        using var response = await client.SendAsync(
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GATE_019_ReplayedRequestIsRejected()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);
        using var scope =
            context.BeginScope(Authorization());

        using var first = Request();

        using var response = await client.SendAsync(
            first,
            TestContext.Current.CancellationToken);

        using var second = Request();

        var exception = await Assert.ThrowsAsync<
            ProviderRequestRejectedException>(
                () => client.SendAsync(
                    second,
                    TestContext.Current.CancellationToken));

        Assert.Equal("Missing or unavailable request authorization.", exception.Reason);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GATE_020_CancelledRequestProducesZeroSends()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);
        using var scope =
            context.BeginScope(Authorization());

        using var request = Request();

        using var cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.SendAsync(
                request,
                cancellation.Token));

        Assert.Equal(0, handler.RequestCount);
    }

    private static async Task AssertRejectedPayload(
        string payload,
        string expectedReason)
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);
        using var scope =
            context.BeginScope(Authorization());

        using var request = Request(payload);

        var exception = await Assert.ThrowsAsync<
            ProviderRequestRejectedException>(
                () => client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken));

        Assert.Equal(expectedReason, exception.Reason);
        Assert.Equal(0, handler.RequestCount);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private int _requestCount;

        public int RequestCount =>
            Volatile.Read(ref _requestCount);

        public byte[]? Payload { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);

            Payload = await request.Content!
                .ReadAsByteArrayAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}")
            };
        }
    }
}