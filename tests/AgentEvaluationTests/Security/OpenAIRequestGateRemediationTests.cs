using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using AI.OpenAI.Transport;
using Organization.Application.Exceptions;
using Organization.Contracts.Security;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Moq;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class OpenAIRequestGateRemediationTests
{
    private const int MaximumRequestBytes = 4 * 1024 * 1024;
    private const string Endpoint = "https://api.openai.com/v1/chat/completions";
    private const string ValidPayload = "{\"model\":\"gpt-6-luna\",\"messages\":[{\"role\":\"user\",\"content\":\"Synthetic request\"}],\"service_tier\":\"default\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":2048}";

    private const string ValidFunctionTools =
    """
    [{"type":"function","function":{"name":"synthetic_tool"}}]
    """;

    private static string ToolChoicePayload(
        string? choice,
        string? tools)
    {
        var payload = ValidPayload;

        if (tools is not null)
        {
            payload = payload.Insert(
                1, "\"tools\":" + tools + ",");
        }

        if (choice is not null)
        {
            payload = payload.Insert(
                1, "\"tool_choice\":" + choice + ",");
        }

        return payload;
    }


    private static ProviderRequestAuthorization Authorization(bool streaming = false)
    {
        var now = DateTimeOffset.UtcNow;
        return new ProviderRequestAuthorization(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "SRE", "OpenAI",
            "gpt-6-luna", "Standard", 2048, streaming, now, now.AddMinutes(2), now);
    }

    private static HttpRequestMessage Request(
        string payload = ValidPayload,
        string endpoint = Endpoint)
    {
        return new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
    }

    private static HttpClient CreateClient(
        ProviderRequestAuthorizationContext context,
        RecordingHandler handler)
    {
        return new HttpClient(new OpenAIRequestGateHandler(
            context,
            new OpenAIRequestValidator(),
            handler,
            SyntheticRequestPolicy.CreateEvaluator(
                TimeProvider.System), SyntheticRequestPolicy.CreateInputBoundEvaluator(),
            SyntheticGateReservationService.Create(context).Object,
            new UsageExecutionContext()));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("\"none\"", false)]
    [InlineData("\"none\"", true)]
    [InlineData("\"auto\"", false)]
    [InlineData("\"auto\"", true)]
    [InlineData("\"required\"", true)]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\"}}",
    true)]
    public async Task GATE_R2_001_SupportedToolChoicesAreAccepted(
    string? choice,
    bool includeTools)
    {
        var payload = ToolChoicePayload(
            choice,
            includeTools ? ValidFunctionTools : null);

        var context =
                new ProviderRequestAuthorizationContext(
                    TimeProvider.System,
                    SyntheticRequestPolicy.CreateEvaluator(
                        TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        using var scope =
            context.BeginScope(Authorization());

        using var request = Request(payload);

        using var response = await client.SendAsync(
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);

        Assert.Equal(
            Encoding.UTF8.GetBytes(payload),
            handler.Payload);

        Assert.Null(context.Current);
    }

    [Theory]
    [InlineData(
    "\"unsupported\"",
    "Unsupported tool choice.")]
    [InlineData(
    "\"AUTO\"",
    "Unsupported tool choice.")]
    [InlineData(
    "\"\"",
    "Unsupported tool choice.")]
    [InlineData(
    "null",
    "Invalid tool choice.")]
    [InlineData(
    "true",
    "Invalid tool choice.")]
    [InlineData(
    "false",
    "Invalid tool choice.")]
    [InlineData(
    "42",
    "Invalid tool choice.")]
    [InlineData(
    "[]",
    "Invalid tool choice.")]
    [InlineData(
    "{}",
    "Only function tool choices are supported.")]
    [InlineData(
    "{\"type\":\"computer_use_preview\"}",
    "Only function tool choices are supported.")]
    [InlineData(
    "{\"type\":\"web_search\"}",
    "Only function tool choices are supported.")]
    [InlineData(
    "{\"type\":\"function\"}",
    "Invalid function tool choice.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":null}",
    "Invalid function tool choice.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":[]}",
    "Invalid function tool choice.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{}}",
    "Invalid function tool choice name.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"\"}}",
    "Invalid function tool choice name.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\" \"}}",
    "Invalid function tool choice name.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":42}}",
    "Invalid function tool choice name.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"unknown_tool\"}}",
    "Selected function tool is not declared.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"SYNTHETIC_TOOL\"}}",
    "Selected function tool is not declared.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\"},\"extra\":true}",
    "Unsupported tool choice property.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\",\"extra\":true}}",
    "Unsupported function tool choice property.")]
    [InlineData(
    "{\"type\":\"function\",\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\"}}",
    "Duplicate JSON property.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\",\"name\":\"other_tool\"}}",
    "Duplicate JSON property.")]
    public async Task GATE_R2_002_InvalidToolChoicesAreRejected(
    string choice,
    string reason)
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        var authorization = Authorization();

        using var scope =
            context.BeginScope(authorization);

        using var request = Request(
            ToolChoicePayload(
                choice,
                ValidFunctionTools));

        await AssertRejected(
            client,
            request,
            handler,
            reason);

        Assert.Equal(authorization, context.Current);
    }

    [Theory]
    [InlineData(
    "\"required\"",
    null,
    "Required tool choice requires function tools.")]
    [InlineData(
    "\"required\"",
    "[]",
    "Required tool choice requires function tools.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\"}}",
    null,
    "Selected function tool is not declared.")]
    [InlineData(
    "{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\"}}",
    "[]",
    "Selected function tool is not declared.")]
    public async Task GATE_R2_003_ChoiceRequiresDeclaredFunctions(
    string choice,
    string? tools,
    string reason)
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        var authorization = Authorization();

        using var scope =
            context.BeginScope(authorization);

        using var request = Request(
            ToolChoicePayload(choice, tools));

        await AssertRejected(
            client,
            request,
            handler,
            reason);

        Assert.Equal(authorization, context.Current);
    }

    [Theory]
    [InlineData(
    "[{\"type\":\"function\",\"function\":{}}]",
    "Invalid function tool name.")]
    [InlineData(
    "[{\"type\":\"function\",\"function\":{\"name\":\"\"}}]",
    "Invalid function tool name.")]
    [InlineData(
    "[{\"type\":\"function\",\"function\":{\"name\":\" \"}}]",
    "Invalid function tool name.")]
    [InlineData(
    "[{\"type\":\"function\",\"function\":{\"name\":42}}]",
    "Invalid function tool name.")]
    [InlineData(
    "[{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\"}},{\"type\":\"function\",\"function\":{\"name\":\"synthetic_tool\"}}]",
    "Duplicate function tool name.")]
    public async Task GATE_R2_004_InvalidFunctionDeclarationsAreRejected(
    string tools,
    string reason)
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        var authorization = Authorization();

        using var scope =
            context.BeginScope(authorization);

        using var request = Request(
            ToolChoicePayload(null, tools));

        await AssertRejected(
            client,
            request,
            handler,
            reason);

        Assert.Equal(authorization, context.Current);
    }

    [Fact]
    public async Task GATE_R2_005_RejectedChoiceDoesNotConsumeAuthorization()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        var authorization = Authorization();

        using var scope =
            context.BeginScope(authorization);

        using var invalidRequest = Request(
            ToolChoicePayload(
                "\"unsupported\"",
                ValidFunctionTools));

        await AssertRejected(
            client,
            invalidRequest,
            handler,
            "Unsupported tool choice.");

        Assert.Equal(authorization, context.Current);

        using var validRequest = Request(
            ToolChoicePayload(
                "\"auto\"",
                ValidFunctionTools));

        using var response = await client.SendAsync(
            validRequest,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);
        Assert.Null(context.Current);
    }

    [Fact]
    public async Task GATE_R2_006_SerializationExceptionRemainsPrimary()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var handler = new RecordingHandler();

        using var client = CreateClient(context, handler);

        var authorization = Authorization();

        using var scope =
            context.BeginScope(authorization);

        var expected = new InvalidOperationException(
            "Synthetic serialization failure.");

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            Endpoint)
        {
            Content = new FailingSerializationContent(expected)
        };

        request.Content.Headers.ContentType =
            new MediaTypeHeaderValue("application/json");

        var actual =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => client.SendAsync(
                    request,
                    TestContext.Current.CancellationToken));

        Assert.Same(expected, actual);
        Assert.Equal(0, handler.RequestCount);
        Assert.Equal(authorization, context.Current);
    }

    private sealed class FailingSerializationContent(
        Exception exception) : HttpContent
    {
        protected override bool TryComputeLength(
            out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context)
        {
            return Task.FromException(exception);
        }

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromException(exception);
        }
    }

    [Fact]
    public async Task GATE_R1_001_CanonicalHostHeaderIsAccepted()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        using var request = Request();
        request.Headers.Host = "api.openai.com";

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal("api.openai.com", handler.Host);
    }

    [Theory]
    [InlineData("evil.example", "Unauthorized Host header.")]
    [InlineData("api.openai.com:443", "Unauthorized Host header.")]
    public async Task GATE_R1_002_003_ForeignOrPortHostIsRejected(string host, string reason)
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        using var request = Request();
        request.Headers.Host = host;

        await AssertRejected(client, request, handler, reason);
    }

    [Fact]
    public async Task GATE_R1_004_NonJsonContentTypeIsRejected()
    {
        using var request = Request();
        request.Content!.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        await AssertRejectedWithAuthorization(request, "Unsupported request content type.");
    }

    [Fact]
    public async Task GATE_R1_005_ContentEncodingIsRejected()
    {
        using var request = Request();
        request.Content!.Headers.ContentEncoding.Add("gzip");
        await AssertRejectedWithAuthorization(request, "Encoded request content is unsupported.");
    }

    [Fact]
    public async Task GATE_R1_006_ExactlyFourMiBIsAcceptedAndTransmittedExactly()
    {
        var payload = PayloadOfLength(MaximumRequestBytes);
        var expected = Encoding.UTF8.GetBytes(payload);
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        using var request = Request(payload);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(expected, handler.Payload);
        Assert.Equal(expected.Length, handler.ContentLength);
    }

    [Fact]
    public async Task GATE_R1_007_AboveFourMiBIsRejectedWithoutSending()
    {
        using var request = Request(PayloadOfLength(MaximumRequestBytes + 1));
        await AssertRejectedWithAuthorization(request, "Request content exceeds the permitted size.");
    }

    [Fact]
    public async Task GATE_R1_008_UnknownLengthOversizeIsRejectedWithoutSending()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new UnknownLengthContent(Encoding.UTF8.GetBytes(PayloadOfLength(MaximumRequestBytes + 1)))
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        Assert.Null(request.Content.Headers.ContentLength);
        await AssertRejected(client, request, handler, "Request content exceeds the permitted size.");
    }

    [Fact]
    public async Task GATE_R1_009_NestedDuplicatePropertiesAreRejected()
    {
        const string payload = "{\"model\":\"gpt-6-luna\",\"messages\":[{\"role\":\"user\",\"content\":\"one\",\"content\":\"two\"}],\"service_tier\":\"default\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":2048}";
        using var request = Request(payload);
        await AssertRejectedWithAuthorization(request, "Duplicate JSON property.");
    }

    [Theory]
    [InlineData("{\"type\":\"image_url\",\"image_url\":{\"url\":\"synthetic://image\"}}")]
    [InlineData("{\"type\":\"input_audio\",\"input_audio\":{\"data\":\"AA==\",\"format\":\"wav\"}}")]
    public async Task GATE_R1_010_011_NonTextContentIsRejected(string content)
    {
        var payload = "{\"model\":\"gpt-6-luna\",\"messages\":[{\"role\":\"user\",\"content\":[" + content + "]}],\"service_tier\":\"default\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":2048}";
        using var request = Request(payload);
        await AssertRejectedWithAuthorization(request, "Only text content is supported.");
    }

    [Fact]
    public async Task GATE_R1_012_HostedToolIsRejected()
    {
        const string payload = "{\"model\":\"gpt-6-luna\",\"messages\":[{\"role\":\"user\",\"content\":\"Synthetic request\"}],\"service_tier\":\"default\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":2048,\"tools\":[{\"type\":\"computer_use_preview\",\"computer_use_preview\":{}}]}";
        using var request = Request(payload);
        await AssertRejectedWithAuthorization(request, "Only function tools are supported.");
    }

    [Fact]
    public async Task GATE_R1_013_StreamingMismatchIsRejected()
    {
        var payload = ValidPayload.Insert(1, "\"stream\":true,");
        using var request = Request(payload);
        await AssertRejectedWithAuthorization(request, "Unauthorized streaming mode.");
    }

    [Fact]
    public async Task GATE_R1_014_UnknownRootPropertyIsRejectedIndependentlyOfN()
    {
        var payload = ValidPayload.Insert(1, "\"synthetic_unknown\":true,");
        using var request = Request(payload);
        await AssertRejectedWithAuthorization(request, "Unsupported request property.");
    }

    [Fact]
    public async Task GATE_R1_015_ExactRequestEnvelopeAndPayloadAreForwarded()
    {
        var expectedPayload = Encoding.UTF8.GetBytes(ValidPayload);
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        using var request = Request();
        request.Headers.Host = "api.openai.com";

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal(new Uri(Endpoint), handler.RequestUri);
        Assert.Equal("api.openai.com", handler.Host);
        Assert.Equal("application/json; charset=utf-8", handler.ContentType);
        Assert.Empty(handler.ContentEncoding);
        Assert.Equal(expectedPayload, handler.Payload);
    }

    [Theory]
    [InlineData("https://api.openai.com/v1/chat/completions#fragment")]
    [InlineData("https://user@api.openai.com/v1/chat/completions")]
    public async Task GATE_R1_016_017_FragmentAndUserInformationAreRejected(string endpoint)
    {
        using var request = Request(endpoint: endpoint);
        await AssertRejectedWithAuthorization(request, "Unauthorized provider destination.");
    }

    [Fact]
    public async Task GATE_R1_Extra_RequestMutationAfterSnapshotCannotChangeForwardedEnvelope()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Host = "api.openai.com";
        var content = new MutatingContent(Encoding.UTF8.GetBytes(ValidPayload), () =>
        {
            request.RequestUri = new Uri("https://attacker.example/redirect");
            request.Headers.Host = "attacker.example";
            request.Content!.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        });
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Content = content;

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(new Uri(Endpoint), handler.RequestUri);
        Assert.Equal("api.openai.com", handler.Host);
        Assert.Equal("application/json", handler.ContentType);
        Assert.Equal(Encoding.UTF8.GetBytes(ValidPayload), handler.Payload);
    }

    [Fact]
    public async Task GATE_R1_Extra_ConflictingTransferFramingIsRejected()
    {
        using var request = Request();
        request.Headers.TransferEncodingChunked = true;
        await AssertRejectedWithAuthorization(request, "Unsupported HTTP framing headers.");
    }

    [Fact]
    public async Task GATE_R1_Extra_MismatchedContentLengthIsRejected()
    {
        using var request = Request();
        request.Content!.Headers.ContentLength -= 1;
        await AssertRejectedWithAuthorization(request, "Content-Length does not match the buffered request.");
    }

    [Fact]
    public async Task GATE_R1_027_ConcurrentHttpRequestsConsumeAuthorizationAtMostOnce()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bothReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var first = SendWhenBothReady();
        var second = SendWhenBothReady();
        await bothReady.Task.WaitAsync(TestContext.Current.CancellationToken);
        release.SetResult();

        var outcomes = await Task.WhenAll(Observe(first), Observe(second));

        Assert.Equal(1, outcomes.Count(result => result));
        Assert.Equal(1, handler.RequestCount);

        async Task<bool> SendWhenBothReady()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new WaitingContent(Encoding.UTF8.GetBytes(ValidPayload), () =>
                {
                    if (Interlocked.Increment(ref started) == 2)
                    {
                        bothReady.TrySetResult();
                    }

                    return release.Task;
                })
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            try
            {
                using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
                return true;
            }
            catch (ProviderRequestRejectedException)
            {
                return false;
            }
        }

        static async Task<bool> Observe(Task<bool> task) => await task;
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"role\":\"SRE\"}")]
    [InlineData("{\"nested\":{\"items\":[{\"enabled\":true}]}}")]
    public async Task SEC004_ValidEmbeddedFunctionArgumentObjectsAreTransmittedUnchanged(
        string arguments)
    {
        await AssertFunctionCallAccepted(
            BuildFunctionCallPayload(JsonSerializer.Serialize(arguments)));
    }

    [Fact]
    public async Task SEC004_FunctionArgumentAtDepthThirtyTwoIsAccepted()
    {
        var arguments = NestedObject(32);
        await AssertFunctionCallAccepted(
            BuildFunctionCallPayload(JsonSerializer.Serialize(arguments)));
    }

    [Theory]
    [InlineData(null, false, "Invalid function call.")]
    [InlineData("null", true, "Invalid function call.")]
    [InlineData("true", true, "Invalid function call.")]
    [InlineData("42", true, "Invalid function call.")]
    [InlineData("[]", true, "Invalid function call.")]
    [InlineData("{}", true, "Invalid function call.")]
    public async Task SEC004_MissingOrNonStringFunctionArgumentsAreRejected(
        string? rawArguments,
        bool includeArguments,
        string reason)
    {
        await AssertFunctionCallRejected(
            BuildFunctionCallPayload(rawArguments, includeArguments),
            reason);
    }

    [Theory]
    [InlineData("", "Function arguments must be serialized JSON.")]
    [InlineData(" \t\n ", "Function arguments must be serialized JSON.")]
    [InlineData("{malformed", "Invalid function argument JSON.")]
    [InlineData("[]", "Function arguments must be a JSON object.")]
    [InlineData("null", "Function arguments must be a JSON object.")]
    [InlineData("true", "Function arguments must be a JSON object.")]
    [InlineData("42", "Function arguments must be a JSON object.")]
    [InlineData("\"ordinary string\"", "Function arguments must be a JSON object.")]
    [InlineData("{\"value\":true,}", "Invalid function argument JSON.")]
    [InlineData("{\"value\":/* comment */true}", "Invalid function argument JSON.")]
    [InlineData("{\"value\":1,\"value\":2}", "Duplicate JSON property.")]
    [InlineData("{\"nested\":{\"value\":1,\"value\":2}}", "Duplicate JSON property.")]
    [InlineData("{\"items\":[{\"value\":1,\"value\":2}]}", "Duplicate JSON property.")]
    public async Task SEC004_MalformedOrNonObjectFunctionArgumentsAreRejected(
        string arguments,
        string reason)
    {
        await AssertFunctionCallRejected(
            BuildFunctionCallPayload(JsonSerializer.Serialize(arguments)),
            reason);
    }

    [Fact]
    public async Task SEC004_FunctionArgumentAboveDepthThirtyTwoIsRejected()
    {
        var arguments = NestedObject(33);
        await AssertFunctionCallRejected(
            BuildFunctionCallPayload(JsonSerializer.Serialize(arguments)),
            "Invalid function argument JSON.");
    }

    [Theory]
    [InlineData(null, false, "synthetic_tool", "assistant", null, null, "Tool call identity is required.")]
    [InlineData(" ", true, "synthetic_tool", "assistant", null, null, "Tool call identity is required.")]
    [InlineData("call-sec004", true, " \t ", "assistant", null, null, "Function name is required.")]
    [InlineData("call-sec004", true, "synthetic_tool", "assistant", "\"unexpected\":true", null, "Unsupported tool call property.")]
    [InlineData("call-sec004", true, "synthetic_tool", "assistant", null, "\"unexpected\":true", "Unsupported function property.")]
    [InlineData("call-sec004", true, "synthetic_tool", "user", null, null, "Invalid tool-call message.")]
    public async Task SEC004_InvalidToolCallEnvelopeIsRejectedBeforeDispatch(
        string? callId,
        bool includeCallId,
        string functionName,
        string messageRole,
        string? additionalCallProperty,
        string? additionalFunctionProperty,
        string reason)
    {
        var payload = BuildFunctionCallPayload(
            rawArguments: "\"{}\"",
            callId: callId,
            includeCallId: includeCallId,
            functionName: functionName,
            messageRole: messageRole,
            additionalCallProperty: additionalCallProperty,
            additionalFunctionProperty: additionalFunctionProperty);
        await AssertFunctionCallRejected(payload, reason);
    }

    private static async Task AssertFunctionCallAccepted(string payload)
    {
        var harness = CreateFunctionCallHarness();
        using var client = harness.Client;
        using var scope = harness.Context.BeginScope(harness.Authorization);
        using var request = Request(payload);

        using var response = await client.SendAsync(
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, harness.Handler.RequestCount);
        Assert.Equal(Encoding.UTF8.GetBytes(payload), harness.Handler.Payload);
        Assert.Null(harness.Context.Current);
        harness.Reservations.Verify(service => service.Reserve(
            It.IsAny<ProviderRequestAuthorization>(),
            It.IsAny<InputTokenBound>(),
            It.IsAny<UsageExecutionContextSnapshot>()), Times.Once);
    }

    private static async Task AssertFunctionCallRejected(
        string payload,
        string reason)
    {
        var harness = CreateFunctionCallHarness();
        using var client = harness.Client;
        using var scope = harness.Context.BeginScope(harness.Authorization);
        using var request = Request(payload);

        await AssertRejected(client, request, harness.Handler, reason);

        Assert.Equal(harness.Authorization, harness.Context.Current);
        harness.Reservations.Verify(service => service.Reserve(
            It.IsAny<ProviderRequestAuthorization>(),
            It.IsAny<InputTokenBound>(),
            It.IsAny<UsageExecutionContextSnapshot>()), Times.Never);
    }

    private static (HttpClient Client,
        ProviderRequestAuthorizationContext Context,
        RecordingHandler Handler,
        Mock<IBudgetReservationService> Reservations,
        ProviderRequestAuthorization Authorization) CreateFunctionCallHarness()
    {
        var context = new ProviderRequestAuthorizationContext(
            TimeProvider.System,
            SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var reservations = SyntheticGateReservationService.Create(context);
        var handler = new RecordingHandler();
        var client = new HttpClient(new OpenAIRequestGateHandler(
            context,
            new OpenAIRequestValidator(),
            handler,
            SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System),
            SyntheticRequestPolicy.CreateInputBoundEvaluator(),
            reservations.Object,
            new UsageExecutionContext()));

        return (client, context, handler, reservations, Authorization());
    }

    private static string BuildFunctionCallPayload(
        string? rawArguments,
        bool includeArguments = true,
        string? callId = "call-sec004",
        bool includeCallId = true,
        string functionName = "synthetic_tool",
        string messageRole = "assistant",
        string? additionalCallProperty = null,
        string? additionalFunctionProperty = null)
    {
        var callIdProperty = includeCallId
            ? $"\"id\":{JsonSerializer.Serialize(callId)},"
            : string.Empty;
        var argumentsProperty = includeArguments
            ? $",\"arguments\":{rawArguments}"
            : string.Empty;
        var functionExtra = additionalFunctionProperty is null
            ? string.Empty
            : $",{additionalFunctionProperty}";
        var callExtra = additionalCallProperty is null
            ? string.Empty
            : $",{additionalCallProperty}";

        return "{\"model\":\"gpt-6-luna\",\"messages\":[{" +
               $"\"role\":{JsonSerializer.Serialize(messageRole)},\"content\":null," +
               "\"tool_calls\":[{" + callIdProperty +
               "\"type\":\"function\",\"function\":{" +
               $"\"name\":{JsonSerializer.Serialize(functionName)}" +
               argumentsProperty + functionExtra + "}" + callExtra +
               "}]}],\"service_tier\":\"default\",\"reasoning_effort\":\"none\",\"max_completion_tokens\":2048}";
    }

    private static string NestedObject(int depth)
    {
        return string.Concat(
            string.Concat(Enumerable.Repeat("{\"nested\":", depth)),
            "{}",
            string.Concat(Enumerable.Repeat("}", depth)));
    }

    private static string PayloadOfLength(int length)
    {
        var minimum = Encoding.UTF8.GetByteCount(ValidPayload);
        if (length < minimum)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        return ValidPayload + new string(' ', length - minimum);
    }

    private static async Task AssertRejectedWithAuthorization(HttpRequestMessage request, string reason)
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var handler = new RecordingHandler();
        using var client = CreateClient(context, handler);
        using var scope = context.BeginScope(Authorization());
        await AssertRejected(client, request, handler, reason);
    }

    private static async Task AssertRejected(
        HttpClient client,
        HttpRequestMessage request,
        RecordingHandler handler,
        string reason)
    {
        var exception = await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => client.SendAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal(reason, exception.Reason);
        Assert.Equal(0, handler.RequestCount);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private int _requestCount;

        public int RequestCount => Volatile.Read(ref _requestCount);
        public byte[]? Payload { get; private set; }
        public HttpMethod? Method { get; private set; }
        public Uri? RequestUri { get; private set; }
        public string? Host { get; private set; }
        public string? ContentType { get; private set; }
        public string[] ContentEncoding { get; private set; } = [];
        public long? ContentLength { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            Method = request.Method;
            RequestUri = request.RequestUri;
            Host = request.Headers.Host;
            ContentType = request.Content?.Headers.ContentType?.ToString();
            ContentEncoding = request.Content?.Headers.ContentEncoding.ToArray() ?? [];
            ContentLength = request.Content?.Headers.ContentLength;
            Payload = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private class ByteArrayContentWithoutLength(byte[] payload) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return stream.WriteAsync(payload).AsTask();
        }

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken)
        {
            return stream.WriteAsync(payload, cancellationToken).AsTask();
        }
    }

    private sealed class UnknownLengthContent(byte[] payload) : ByteArrayContentWithoutLength(payload);

    private sealed class MutatingContent(byte[] payload, Action onWrite) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = payload.Length;
            return true;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            onWrite();
            await stream.WriteAsync(payload);
        }

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken)
        {
            onWrite();
            await stream.WriteAsync(payload, cancellationToken);
        }
    }

    private sealed class WaitingContent(
        byte[] payload,
        Func<Task> waitBeforeWrite) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = payload.Length;
            return true;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            throw new NotSupportedException("The cancellation-aware serialization overload is required.");
        }

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken)
        {
            await waitBeforeWrite().WaitAsync(cancellationToken);
            await stream.WriteAsync(payload, cancellationToken);
        }
    }
}
