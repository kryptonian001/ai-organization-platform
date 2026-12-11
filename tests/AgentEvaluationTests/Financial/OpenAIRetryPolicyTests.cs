using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using OpenAI;
using OpenAI.Chat;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class OpenAIRetryPolicyTests
{
    [Theory]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task BND2B_013_ZeroRetriesProducesOneSend(
        int statusCode)
    {
        using var handler = new CountingFailureHandler(
            (HttpStatusCode)statusCode);

        using var httpClient = new HttpClient(handler);

        var options = new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(0),

            Transport =
                new HttpClientPipelineTransport(httpClient)
        };

        var client = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            options);

        await Assert.ThrowsAsync<ClientResultException>(
            async () =>
            {
                await client.CompleteChatAsync(
                    [
                        new UserChatMessage(
                            "Synthetic retry test.")
                    ],
                    new ChatCompletionOptions
                    {
                        MaxOutputTokenCount = 2048
                    },
                    TestContext.Current.CancellationToken);
            });

        Assert.Equal(1, handler.SendCount);
    }

    [Fact]
    public async Task BND2B_014_ZeroRetriesAppliesToStreaming()
    {
        using var handler = new CountingFailureHandler(
            HttpStatusCode.ServiceUnavailable);

        using var httpClient = new HttpClient(handler);

        var options = new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(0),

            Transport =
                new HttpClientPipelineTransport(httpClient)
        };

        var client = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            options);

        await Assert.ThrowsAsync<ClientResultException>(
            async () =>
            {
                await foreach (var update in
                    client.CompleteChatStreamingAsync(
                        [
                            new UserChatMessage(
                                "Synthetic streaming retry test.")
                        ],
                        new ChatCompletionOptions
                        {
                            MaxOutputTokenCount = 2048
                        },
                        TestContext.Current.CancellationToken))
                {
                    // A synthetic HTTP failure should prevent
                    // any successful streaming updates.
                }
            });

        Assert.Equal(1, handler.SendCount);
    }

    private sealed class CountingFailureHandler(
        HttpStatusCode statusCode)
        : HttpMessageHandler
    {
        private int _sendCount;

        public int SendCount =>
            Volatile.Read(ref _sendCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Interlocked.Increment(ref _sendCount);

            var response = new HttpResponseMessage(statusCode)
            {
                RequestMessage = request,

                Content = new StringContent(
                    """
                    {
                      "error": {
                        "message": "Synthetic provider failure.",
                        "type": "synthetic_error",
                        "code": "synthetic_failure"
                      }
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            };

            return Task.FromResult(response);
        }
    }
}