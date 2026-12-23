using System.ClientModel;
using System.Net;
using System.Text;
using System.Text.Json;
using AI.Ollama;
using AI.Ollama.Transport;
using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class OllamaTransportTests
{
    private static readonly Guid ExecutionId =
        Guid.Parse("d82c71bd-b5a3-4f90-b2d0-81d43f385a5a");

    [Fact]
    public async Task SerializedRequestUsesOnlyApprovedEndpointModelAndOutputLimit()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        using var client = CreateClient(terminal);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken);

        var sent = Assert.Single(terminal.Requests);
        Assert.Equal("POST", sent.Method);
        Assert.Equal(
            "http://127.0.0.1:11434/v1/chat/completions",
            sent.Uri);

        using var payload = JsonDocument.Parse(sent.Body);
        var root = payload.RootElement;
        Assert.Equal(OllamaPolicy.Model, root.GetProperty("model").GetString());
        var outputLimit = root.TryGetProperty("max_tokens", out var maxTokens)
            ? maxTokens.GetInt32()
            : root.GetProperty("max_completion_tokens").GetInt32();
        Assert.InRange(outputLimit, 1, OllamaPolicy.MaximumOutputTokens);
        Assert.Equal("Synthetic Ollama response", response.Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2048)]
    public async Task ApprovedOutputLimitBoundaryIsSerialized(int maximum)
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        using var client = CreateClient(terminal);

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "synthetic request")],
            new ChatOptions { MaxOutputTokens = maximum },
            TestContext.Current.CancellationToken);

        using var payload = JsonDocument.Parse(Assert.Single(terminal.Requests).Body);
        var root = payload.RootElement;
        var serializedMaximum = root.TryGetProperty("max_tokens", out var maxTokens)
            ? maxTokens.GetInt32()
            : root.GetProperty("max_completion_tokens").GetInt32();
        Assert.Equal(maximum, serializedMaximum);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2049)]
    public async Task InvalidOutputLimitIsRejectedBeforeTerminalSend(int maximum)
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        using var client = CreateClient(terminal);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "synthetic request")],
                new ChatOptions { MaxOutputTokens = maximum },
                TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task CallerCannotOverrideModelOrSupplyNativeOptions()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        using var client = CreateClient(terminal);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "synthetic request")],
                new ChatOptions { ModelId = "other-model" },
                TestContext.Current.CancellationToken));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "synthetic request")],
                new ChatOptions
                {
                    RawRepresentationFactory = _ => new object()
                },
                TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task UnsuccessfulProviderResponseIsNotRetriedOrRoutedElsewhere()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion(
                    statusCode: HttpStatusCode.ServiceUnavailable)));
        using var client = CreateClient(terminal);

        var exception = await Assert.ThrowsAsync<ClientResultException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((int)HttpStatusCode.ServiceUnavailable, exception.Status);
        Assert.Equal(1, terminal.SendCount);
        Assert.Equal(
            "http://127.0.0.1:11434/v1/chat/completions",
            Assert.Single(terminal.Requests).Uri);
    }

    [Fact]
    public async Task PreCancelledStreamingAndNonStreamingCallsNeverReachTerminal()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        using var client = CreateClient(terminal);
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "synthetic request")],
                cancellationToken: source.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync(
                               [new ChatMessage(ChatRole.User, "synthetic request")],
                               cancellationToken: source.Token))
            {
            }
        });

        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task CancellationDuringSyntheticRequestPropagatesAfterSingleDispatch()
    {
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new SyntheticOllamaTerminalHandler(
            async (_, cancellationToken) =>
            {
                started.TrySetResult();
                await Task.Delay(OllamaTestHost.WaitLimit, cancellationToken);
                throw new InvalidOperationException("Unreachable synthetic response.");
            });
        using var client = CreateClient(terminal);
        using var source = new CancellationTokenSource();

        var request = client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "synthetic request")],
            cancellationToken: source.Token);
        try
        {
            await OllamaTestHost.UntilDispatchedAsync(started.Task, request);
            source.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(
                OllamaTestHost.WaitLimit, TestContext.Current.CancellationToken));
        }
        finally
        {
            source.Cancel();
        }

        Assert.Equal(1, terminal.SendCount);
    }

    [Fact]
    public void AdapterDoesNotExposeRawNativeClientOrAnUnkeyedProvider()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        using var client = CreateClient(terminal);

        Assert.Same(client, client.GetService(typeof(IChatClient)));
        Assert.Null(client.GetService(typeof(OpenAI.Chat.ChatClient)));
        Assert.Null(client.GetService(typeof(HttpClient)));
        Assert.Null(client.GetService(typeof(OllamaTerminalFactory)));
        Assert.Null(client.GetService(typeof(OllamaRequestGateHandler)));
        Assert.Null(client.GetService(typeof(IChatClient), "other-key"));
    }

    [Fact]
    public void ProductionTerminalDisablesRedirectsProxyAndCookies()
    {
        using var terminal = Assert.IsType<SocketsHttpHandler>(OllamaTerminalFactory.Create());

        Assert.False(terminal.AllowAutoRedirect);
        Assert.False(terminal.UseProxy);
        Assert.False(terminal.UseCookies);
    }

    [Fact]
    public async Task RequestGateRejectsUnauthorizedEnvelopesAndPayloadsWithoutDispatch()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        const string destination = "Unauthorized Ollama destination.";
        const string outputLimit = "Unauthorized output-token limit.";
        var invalidRequests = new (string Uri, string Method, string? Host,
            string ContentType, string? Encoding, string Body)[]
        {
            ("http://localhost:11434/v1/chat/completions", "POST", null,
                "application/json", null, ValidPayload()),
            ("http://127.0.0.1:11415/v1/chat/completions", "POST", null,
                "application/json", null, ValidPayload()),
            ("http://127.0.0.1:11434/v1/other", "POST", null,
                "application/json", null, ValidPayload()),
            ("https://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null, ValidPayload()),
            ("http://127.0.0.1:11434/v1/chat/completions?x=1", "POST", null,
                "application/json", null, ValidPayload()),
            ("http://127.0.0.1:11434/v1/chat%2fcompletions", "POST", null,
                "application/json", null, ValidPayload()),
            ("http://127.0.0.1:11434/v1/chat/completions", "GET", null,
                "application/json", null, ValidPayload()),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", "example.com",
                "application/json", null, ValidPayload()),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "text/plain", null, ValidPayload()),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", "gzip", ValidPayload()),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                "{\"model\":\"qwen3:8b-q4_K_M\",\"model\":\"qwen3:8b-q4_K_M\",\"messages\":[{\"role\":\"user\",\"content\":\"x\"}],\"max_tokens\":1}"),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                "{\"model\":\"alternate-model\",\"messages\":[{\"role\":\"user\",\"content\":\"x\"}],\"max_tokens\":1}"),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                ValidPayload().Replace("}", ",\"unsupported\":true}", StringComparison.Ordinal)),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                ValidPayload().Replace("\"content\":\"x\"", "\"content\":[{\"type\":\"image_url\",\"image_url\":{}}]", StringComparison.Ordinal)),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                ValidPayload().Replace("\"messages\"", "\"tools\":[{\"type\":\"computer\"}],\"messages\"", StringComparison.Ordinal)),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                "{\"model\":\"qwen3:8b-q4_K_M\",\"messages\":[{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"type\":\"computer\",\"function\":{\"name\":\"x\",\"arguments\":\"{}\"}}]}],\"max_tokens\":1}"),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                ValidPayload().Replace("\"max_tokens\":1", "\"max_tokens\":0", StringComparison.Ordinal)),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                ValidPayload().Replace("\"max_tokens\":1", "\"max_tokens\":2049", StringComparison.Ordinal)),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                ValidPayload().Replace("\"max_tokens\":1", "\"max_tokens\":1,\"max_completion_tokens\":1", StringComparison.Ordinal)),
            ("http://127.0.0.1:11434/v1/chat/completions", "POST", null,
                "application/json", null,
                new string(' ', OllamaPolicy.MaximumRequestBytes + 1))
        };
        string[] expectedReasons =
        [
            destination,
            destination,
            destination,
            destination,
            destination,
            destination,
            "Unauthorized HTTP method.",
            "Unauthorized Host header.",
            "Unsupported request content.",
            "Unsupported request content.",
            "Duplicate request property.",
            "Unauthorized Ollama model.",
            "Unsupported local inference property.",
            "Only text content is supported.",
            "Only function tools are supported.",
            "Only function tool calls are supported.",
            outputLimit,
            outputLimit,
            "Exactly one output-token limit is required.",
            "Local inference payload limit exceeded."
        ];
        Assert.Equal(invalidRequests.Length, expectedReasons.Length);

        using var gate = new OllamaRequestGateHandler(
            () => ExecutionId,
            new OllamaExecutionQuota(),
            terminal);
        using var invoker = new HttpMessageInvoker(gate);

        foreach (var (invalid, reason) in invalidRequests.Zip(expectedReasons))
        {
            using var request = new HttpRequestMessage(
                new HttpMethod(invalid.Method),
                invalid.Uri);
            request.Content = new StringContent(
                invalid.Body,
                Encoding.UTF8,
                invalid.ContentType);
            if (invalid.Host is not null)
            {
                request.Headers.Host = invalid.Host;
            }

            if (invalid.Encoding is not null)
            {
                request.Content.Headers.ContentEncoding.Add(invalid.Encoding);
            }

            var sendsBefore = terminal.SendCount;
            var exception = await Record.ExceptionAsync(async () =>
            {
                using var response = await invoker.SendAsync(
                    request,
                    TestContext.Current.CancellationToken);
            });
            Assert.Equal(sendsBefore, terminal.SendCount);
            Assert.Equal(reason, Assert.IsType<InvalidOperationException>(exception).Message);
        }
    }

    [Fact]
    public async Task RequestQuotaIsSharedPerExecutionAndAllowsFreshExecution()
    {
        var firstTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var secondTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var otherTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var quota = new OllamaExecutionQuota();
        var sharedExecution = Guid.NewGuid();
        var separateExecution = Guid.NewGuid();
        using var firstGate = new OllamaRequestGateHandler(
            () => sharedExecution,
            quota,
            firstTerminal);
        using var secondGate = new OllamaRequestGateHandler(
            () => sharedExecution,
            quota,
            secondTerminal);
        using var otherExecutionGate = new OllamaRequestGateHandler(
            () => separateExecution,
            quota,
            otherTerminal);
        using var firstInvoker = new HttpMessageInvoker(firstGate);
        using var secondInvoker = new HttpMessageInvoker(secondGate);
        using var otherExecutionInvoker = new HttpMessageInvoker(otherExecutionGate);

        var firstHalf = OllamaPolicy.MaximumRequestsPerExecution / 2;
        for (var i = 0; i < firstHalf; i++)
        {
            using var response = await SendValid(firstInvoker);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        for (var i = firstHalf; i < OllamaPolicy.MaximumRequestsPerExecution; i++)
        {
            using var response = await SendValid(secondInvoker);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(firstHalf, firstTerminal.SendCount);
        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution - firstHalf,
            secondTerminal.SendCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SendValid(secondInvoker));
        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution - firstHalf,
            secondTerminal.SendCount);

        for (var i = 0; i < OllamaPolicy.MaximumRequestsPerExecution; i++)
        {
            using var separateResponse = await SendValid(otherExecutionInvoker);
            Assert.Equal(HttpStatusCode.OK, separateResponse.StatusCode);
        }

        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution, otherTerminal.SendCount);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => SendValid(otherExecutionInvoker));
        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution, otherTerminal.SendCount);
    }

    [Fact]
    public async Task ConcurrentQuotaReservationsAreAtomicAndFailedDispatchesAreNotRefunded()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var quota = new OllamaExecutionQuota();
        var executionId = Guid.NewGuid();
        using var gate = new OllamaRequestGateHandler(
            () => executionId,
            quota,
            terminal);
        using var invoker = new HttpMessageInvoker(gate);

        var attempts = Enumerable.Range(0, 64).Select(async _ =>
        {
            try
            {
                using var response = await SendValid(invoker);
                return response.StatusCode == HttpStatusCode.ServiceUnavailable;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        });
        var dispatchedFailures = await Task.WhenAll(attempts);

        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution,
            dispatchedFailures.Count(dispatched => dispatched));
        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution, terminal.SendCount);

        await Assert.ThrowsAsync<InvalidOperationException>(() => SendValid(invoker));
        Assert.Equal(OllamaPolicy.MaximumRequestsPerExecution, terminal.SendCount);
    }

    private static OllamaChatClient CreateClient(
        SyntheticOllamaTerminalHandler terminal) =>
        new(
            () => ExecutionId,
            new OllamaExecutionQuota(),
            terminal);

    private static string ValidPayload() =>
        "{\"model\":\"qwen3:8b-q4_K_M\",\"messages\":[{\"role\":\"user\",\"content\":\"x\"}],\"max_tokens\":1}";

    private static async Task<HttpResponseMessage> SendValid(
        HttpMessageInvoker invoker)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            OllamaPolicy.ChatCompletionEndpoint)
        {
            Content = new StringContent(
                ValidPayload(),
                Encoding.UTF8,
                "application/json")
        };

        return await invoker.SendAsync(
            request,
            TestContext.Current.CancellationToken);
    }
}
