using System.ClientModel;
using System.ClientModel.Primitives;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Organization.Contracts.Financial;
using Organization.Application.Services.Financial;
using Xunit;

#pragma warning disable OPENAI001

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class OpenAIStreamingBillingMetadataTests
{
    private static IChatClient CreateClient(SyntheticOpenAIBillingTransport transport)
    {
        var http = new HttpClient(transport);
        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(http)
            });

        return native.AsIChatClient();
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task R2_STREAM_001_through_006_IndependentCompletionSignals(
        bool includeUsage,
        bool includeFinishReason,
        bool includeDoneMarker)
    {
        var fixture = OpenAIBillingResponseFixtures.BuildStreamingFixture(
            includeUsage,
            includeFinishReason,
            includeDoneMarker);

        if (includeDoneMarker)
        {
            Assert.Contains("data: [DONE]", fixture);
        }
        else
        {
            Assert.DoesNotContain("data: [DONE]", fixture);
        }

        using var nativeTransport = new SyntheticOpenAIBillingTransport();
        nativeTransport.EnqueueSse(fixture);
        using var nativeHttp = new HttpClient(nativeTransport);
        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(nativeHttp)
            });

        ChatTokenUsage? nativeUsage = null;
        var nativeException = await Record.ExceptionAsync(async () =>
        {
            await foreach (var update in native.CompleteChatStreamingAsync(
                [new UserChatMessage("Synthetic stream matrix")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
                nativeUsage = update.Usage ?? nativeUsage;
            }
        });

        Assert.Null(nativeException);
        if (includeUsage)
        {
            Assert.NotNull(nativeUsage);
            Assert.Equal(10_000, nativeUsage.InputTokenCount);
            Assert.Equal(1_000, nativeUsage.OutputTokenCount);
            Assert.Equal(11_000, nativeUsage.TotalTokenCount);
        }
        else
        {
            Assert.Null(nativeUsage);
        }

        var recorder = new InMemoryUsageRecorder();
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(fixture);
        var context = new UsageExecutionContext();
        using var applicationClient = new UsageTrackingChatClient(
            CreateClient(transport),
            recorder,
            context,
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            requestedProcessingTier: ProcessingTiers.Standard);

        var applicationException = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in applicationClient.GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic stream application matrix")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        });

        Assert.Null(applicationException);
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
        if (includeUsage)
        {
            Assert.Equal(10_000, record.InputTokens);
            Assert.Equal(1_000, record.OutputTokens);
            Assert.Equal(11_000, record.TotalTokens);
        }
        else
        {
            Assert.False(record.HasUsageData);
        }
    }

    [Fact]
    public async Task META_041_through_045_FinalStreamingUsagePropagatesNativeFields()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: true));

        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(new HttpClient(transport))
            });

        ChatTokenUsage? usage = null;
        var model = (string?)null;
        ChatServiceTier? tier = null;

        await foreach (var update in native.CompleteChatStreamingAsync(
            [new UserChatMessage("Synthetic streaming metadata")],
            new ChatCompletionOptions { MaxOutputTokenCount = 2048 },
            TestContext.Current.CancellationToken))
        {
            usage = update.Usage ?? usage;
            model = update.Model ?? model;
            tier = update.ServiceTier ?? tier;
        }

        Assert.NotNull(usage);
        Assert.Equal(10_000, usage.InputTokenCount);
        Assert.Equal(1_000, usage.OutputTokenCount);
        Assert.Equal(11_000, usage.TotalTokenCount);
        Assert.Equal(4_000, usage.InputTokenDetails.CachedTokenCount);
        Assert.Equal(300, usage.OutputTokenDetails.ReasoningTokenCount);
        Assert.Equal("gpt-6-luna", model);
        Assert.Equal(ChatServiceTier.Default, tier);
        Assert.Null(typeof(ChatInputTokenUsageDetails).GetProperty("CacheWriteTokenCount"));
    }

    [Fact]
    public async Task META_046_and_052_NoFinalUsageOrCompletionMarkerRemainUnknown()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: false, includeCompletionMarker: false));
        using var client = new OpenAIProcessingTierChatClient(
            CreateClient(transport),
            "gpt-6-luna",
            new OutputTokenLimitPolicy(2048));

        UsageDetails? usage = null;
        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic missing stream usage")],
            new ChatOptions { MaxOutputTokens = 2048 },
            TestContext.Current.CancellationToken))
        {
            foreach (var content in update.Contents)
            {
                if (content is UsageContent usageContent)
                {
                    usage = usageContent.Details;
                }
            }
        }

        Assert.Null(usage);
    }

    [Fact]
    public async Task META_047_MultipleUsageReportsAreObservedByApplicationAccumulator()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.MultipleUsageStreamingFixture());
        using var client = CreateClient(transport);

        var usageReports = 0;
        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic multiple usage reports")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            if (update.Contents.Any(content => content is UsageContent))
            {
                usageReports++;
            }
        }

        Assert.Equal(2, usageReports);

        using var ambiguousTransport = new SyntheticOpenAIBillingTransport();
        ambiguousTransport.EnqueueSse(OpenAIBillingResponseFixtures.MultipleUsageStreamingFixture());
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        using var applicationClient = new UsageTrackingChatClient(
            new OpenAIProcessingTierChatClient(
                CreateClient(ambiguousTransport),
                "gpt-6-luna",
                new OutputTokenLimitPolicy(2048)),
            recorder,
            context,
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            requestedProcessingTier: ProcessingTiers.Standard);

        await foreach (var _ in applicationClient.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic ambiguous stream usage")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
        }

        var record = Assert.Single(recorder.GetRecords());
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal(BillingEvidenceStatus.Ambiguous, record.MetadataEvidence?.MetadataStatus);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
    }

    [Fact]
    public async Task R2_CANCEL_002_PartialStreamingOutputCancelsWithoutConvertingUsageToZero()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var stream = new ControllableSseStream();
        transport.SetRawResponseFactory((_, _, _) =>
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StreamContent(stream)
            };
            response.Content.Headers.ContentType =
                new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
            response.Headers.TryAddWithoutValidation("x-request-id", "req_cancel_partial");
            return Task.FromResult(response);
        });

        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        using var applicationClient = new UsageTrackingChatClient(
            CreateClient(transport),
            recorder,
            context,
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            requestedProcessingTier: ProcessingTiers.Standard);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        var partialObserved = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var request = Task.Run(async () =>
        {
            await foreach (var update in applicationClient.GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "R2 partial stream")],
                cancellationToken: cancellation.Token))
            {
                if (update.Contents.Any(content =>
                    content is TextContent text &&
                    text.Text.Contains("Synthetic partial", StringComparison.Ordinal)))
                {
                    partialObserved.TrySetResult(true);
                }
            }
        });

        await stream.WaitUntilInitialDeliveredAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        await partialObserved.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));
        stream.ReleaseBlockedRead();

        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Cancelled, record.Status);
        Assert.False(record.HasUsageData);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task META_048_049_050_CancellationWithoutUsageRemainsCancelled(bool cancelBeforeAdvance)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: false));
        using var client = CreateClient(transport);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (cancelBeforeAdvance)
        {
            cancellation.Cancel();
        }

        var exception = await Record.ExceptionAsync(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic cancelled stream")],
                cancellationToken: cancellation.Token))
            {
                if (!cancelBeforeAdvance)
                {
                    cancellation.Cancel();
                }
            }
        });

        Assert.True(cancellation.IsCancellationRequested);
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task META_051_MalformedStreamingUsageIsNotInvented()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse("data: {not-json}\n\ndata: [DONE]\n\n");
        using var client = CreateClient(transport);

        var exception = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic malformed stream")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        });

        Assert.IsAssignableFrom<Exception>(exception);
    }

    [Fact]
    public async Task META_053_054_55_ModelTierAndRequestIdAcrossUpdates()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: true), "req_stream_meta_055");
        using var client = new OpenAIProcessingTierChatClient(
            CreateClient(transport),
            "gpt-6-luna",
            new OutputTokenLimitPolicy(2048));

        var sawModel = false;
        var sawTier = false;

        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic streaming identity")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            sawModel |= update.ModelId == "gpt-6-luna";
            sawTier |= update.AdditionalProperties?.TryGetValue(
                Organization.Contracts.Usage.ProviderUsageMetadata.ActualProcessingTier,
                out _) == true;
        }

        Assert.True(sawModel);
        Assert.True(sawTier);
        Assert.Equal(1, transport.SendCount);
        // The streaming SDK update has no typed request-ID property.
        Assert.Null(typeof(StreamingChatCompletionUpdate).GetProperty("RequestId"));
        Assert.NotNull(typeof(TokenUsageRecord).GetProperty("ProviderRequestId"));
    }

    private sealed class ControllableSseStream : Stream
    {
        private readonly byte[] _initial =
            System.Text.Encoding.UTF8.GetBytes(
                "data: {\"id\":\"chatcmpl-partial\",\"object\":\"chat.completion.chunk\",\"created\":1767225600,\"model\":\"gpt-6-luna\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Synthetic partial\"},\"finish_reason\":null}]}\n\n");
        private readonly TaskCompletionSource<bool> _blocked =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _initialDelivered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override async Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            if (_position < _initial.Length)
            {
                var copyCount = Math.Min(count, _initial.Length - _position);
                _initial.AsSpan(_position, copyCount).CopyTo(buffer.AsSpan(offset, copyCount));
                _position += copyCount;
                if (_position == _initial.Length)
                {
                    _initialDelivered.TrySetResult(true);
                }
                return copyCount;
            }

            await _blocked.Task.WaitAsync(cancellationToken);
            return 0;
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (_position < _initial.Length)
            {
                var count = Math.Min(buffer.Length, _initial.Length - _position);
                _initial.AsSpan(_position, count).CopyTo(buffer.Span);
                _position += count;
                if (_position == _initial.Length)
                {
                    _initialDelivered.TrySetResult(true);
                }
                return count;
            }

            await _blocked.Task.WaitAsync(cancellationToken);
            return 0;
        }

        public void ReleaseBlockedRead()
        {
            _blocked.TrySetResult(true);
        }

        public Task WaitUntilInitialDeliveredAsync(CancellationToken cancellationToken)
        {
            return _initialDelivered.Task.WaitAsync(cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ReleaseBlockedRead();
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
