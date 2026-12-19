using System.Net;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using AI.OpenAI.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Contracts.Usage;
using Organization.Contracts.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Infrastructure.Usage;
using System.ClientModel;
using System.ClientModel.Primitives;
using OpenAI;
using OpenAI.Chat;
using Xunit;

#pragma warning disable OPENAI001

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class BillingMetadataConcurrencyTests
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

    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOpenAIBillingTransport transport)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddInMemoryCollection(settings);
                });
                builder.ConfigureTestServices(services =>
                {
                    SyntheticIntegrationTestHost.RegisterSyntheticPricingScheduleValidator(services);
                    SyntheticIntegrationTestHost.RegisterSyntheticFinancialAuthority(services, settings);
                    SyntheticIntegrationTestHost.RegisterSyntheticExecutionContext(services);
                    services.RemoveAll<HttpMessageHandler>();
                    services.AddSingleton<HttpMessageHandler>(transport);
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(services, transport);
                    SyntheticIntegrationTestHost.RegisterSyntheticInputTokenBoundCalculator(services);
                });
            });
    }

    private static string R1Marker(string body) =>
        SyntheticOpenAIBillingTransport.MatchUserMarker(body, "R1-A", "R1-B", "R1-C");

    private static SyntheticBillingResponse R1Response(string marker)
    {
        var number = marker switch { "R1-A" => 1, "R1-B" => 2, "R1-C" => 3, _ => throw new InvalidOperationException("Unexpected marker.") };
        return new SyntheticBillingResponse(
            OpenAIBillingResponseFixtures.ConcurrentUsageFixture(
                marker, $"completion_r1_{number}", 10_000 * number, 1_000 * number,
                11_000 * number, 4_000 * number, 300 * number),
            "application/json", HttpStatusCode.OK, $"req_r1_{number}");
    }

    private static Task<ChatResponse> R1Start(
        IChatClient client, UsageExecutionContext context, Guid execution, Guid assignment,
        string marker, CancellationToken cancellationToken)
    {
        using var scope = context.BeginScope(execution, assignment);
        return client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, marker)],
            cancellationToken: cancellationToken);
    }

    private static void R1AssertRecord(
        TokenUsageRecord record, Guid execution, Guid assignment, string employee, int number)
    {
        Assert.NotEqual(Guid.Empty, record.RequestId);
        Assert.Equal(execution, record.ExecutionId);
        Assert.Equal(assignment, record.AssignmentId);
        Assert.Equal(employee, record.AgentName);
        Assert.Equal(SyntheticIntegrationTestHost.ExpectedEmployee(employee), record.EmployeeIdentity);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal(10_000 * number, record.InputTokens);
        Assert.Equal(1_000 * number, record.OutputTokens);
        Assert.Equal(11_000 * number, record.TotalTokens);
        Assert.Equal(4_000 * number, record.CachedInputTokens);
        Assert.Equal(300 * number, record.ReasoningTokens);
        Assert.Equal($"req_r1_{number}", record.ProviderRequestId);
        Assert.Equal($"completion_r1_{number}", record.ProviderCompletionId);
        Assert.Equal("gpt-6-luna", record.RequestedModel);
        Assert.Equal("gpt-6-luna", record.ActualModel);
        Assert.Equal("Standard", record.RequestedProcessingTier);
        Assert.Equal("Standard", record.ActualProcessingTier);
    }

    private static void R1AssertFinancialRecord(UsageCostRecord financial, TokenUsageRecord usage)
    {
        Assert.Equal(usage.RequestId, financial.RequestId);
        Assert.Equal(usage.ExecutionId, financial.ExecutionId);
        Assert.Equal(usage.AssignmentId, financial.AssignmentId);
        Assert.Equal(usage.EmployeeIdentity, financial.EmployeeIdentity);
        Assert.Null(financial.TotalCost);
        var expectedStatus = usage.MetadataEvidence?.CacheWrite?.Status == BillingEvidenceStatus.Unsupported
            ? UsageCostStatus.UnsupportedBillingEvidence
            : UsageCostStatus.Unknown;
        Assert.Equal(expectedStatus, financial.Status);
    }

    [Fact]
    public async Task R1_ConcurrentOutOfOrderRequestsRecordIndependentMetadata()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var a = new SyntheticRequestCheckpoint();
        var b = new SyntheticRequestCheckpoint();
        transport.SetRequestSpecificResponseFactory(async (_, body, cancellationToken) =>
        {
            var marker = R1Marker(body);
            await (marker switch { "R1-A" => a, "R1-B" => b, _ => throw new InvalidOperationException("Unexpected request.") })
                .EnterAndWaitAsync(cancellationToken);
            return R1Response(marker);
        });
        await using var factory = CreateFactory(transport);
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var executionA = Guid.NewGuid(); var assignmentA = Guid.NewGuid();
        var executionB = Guid.NewGuid(); var assignmentB = Guid.NewGuid();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var taskA = R1Start(factory.Services.GetRequiredKeyedService<IChatClient>("CTO"), context, executionA, assignmentA, "R1-A", timeout.Token);
            await a.WaitUntilEnteredAsync(timeout.Token);
            var taskB = R1Start(factory.Services.GetRequiredKeyedService<IChatClient>("SRE"), context, executionB, assignmentB, "R1-B", timeout.Token);
            await b.WaitUntilEnteredAsync(timeout.Token);
            Assert.False(taskA.IsCompleted);
            Assert.False(taskB.IsCompleted);
            b.Release();
            await taskB.WaitAsync(timeout.Token);
            Assert.False(taskA.IsCompleted);
            var usageB = Assert.Single(recorder.GetRecords());
            R1AssertRecord(usageB, executionB, assignmentB, "SRE", 2);
            var financialB = Assert.Single(factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords());
            R1AssertFinancialRecord(financialB, usageB);
            a.Release();
            await taskA.WaitAsync(timeout.Token);
            var records = recorder.GetRecords();
            Assert.Equal(2, transport.SendCount);
            Assert.Equal(2, records.Count);
            R1AssertRecord(Assert.Single(records, r => r.ExecutionId == executionA), executionA, assignmentA, "CTO", 1);
            R1AssertRecord(Assert.Single(records, r => r.ExecutionId == executionB), executionB, assignmentB, "SRE", 2);
            Assert.Equal(2, records.Select(r => r.RequestId).Distinct().Count());
            var financialRecords = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords();
            Assert.Equal(2, financialRecords.Count);
            foreach (var usage in records)
            {
                R1AssertFinancialRecord(Assert.Single(financialRecords, record => record.RequestId == usage.RequestId), usage);
            }
        }
        finally { a.Release(); b.Release(); timeout.Cancel(); }
    }

    [Fact]
    public async Task R1_CancellationWhileAnotherRequestIsActiveDoesNotLeakToSubsequentRequest()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var a = new SyntheticRequestCheckpoint();
        var b = new SyntheticRequestCheckpoint();
        transport.SetRequestSpecificResponseFactory(async (_, body, cancellationToken) =>
        {
            var marker = R1Marker(body);
            if (marker == "R1-A") await a.EnterAndWaitAsync(cancellationToken);
            if (marker == "R1-B") await b.EnterAndWaitAsync(cancellationToken);
            return R1Response(marker);
        });
        await using var factory = CreateFactory(transport);
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var executionA = Guid.NewGuid(); var assignmentA = Guid.NewGuid();
        var executionB = Guid.NewGuid(); var assignmentB = Guid.NewGuid();
        var executionC = Guid.NewGuid(); var assignmentC = Guid.NewGuid();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var cancelA = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        try
        {
            var taskA = R1Start(factory.Services.GetRequiredKeyedService<IChatClient>("CTO"), context, executionA, assignmentA, "R1-A", cancelA.Token);
            await a.WaitUntilEnteredAsync(timeout.Token);
            var taskB = R1Start(factory.Services.GetRequiredKeyedService<IChatClient>("SRE"), context, executionB, assignmentB, "R1-B", timeout.Token);
            await b.WaitUntilEnteredAsync(timeout.Token);
            Assert.False(taskA.IsCompleted);
            Assert.False(taskB.IsCompleted);
            cancelA.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await taskA.WaitAsync(timeout.Token));
            Assert.False(taskB.IsCompleted);
            b.Release();
            await taskB.WaitAsync(timeout.Token);
            await R1Start(factory.Services.GetRequiredKeyedService<IChatClient>("QAEngineer"), context, executionC, assignmentC, "R1-C", timeout.Token).WaitAsync(timeout.Token);
            var records = recorder.GetRecords();
            Assert.Equal(3, transport.SendCount);
            Assert.Equal(3, records.Count);
            var cancelled = Assert.Single(records, r => r.ExecutionId == executionA);
            Assert.Equal(assignmentA, cancelled.AssignmentId);
            Assert.Equal("CTO", cancelled.AgentName);
            Assert.Equal("synthetic-employee-cto", cancelled.EmployeeIdentity);
            Assert.NotEqual(Guid.Empty, cancelled.RequestId);
            Assert.Equal(UsageExecutionStatus.Cancelled, cancelled.Status);
            Assert.False(cancelled.HasUsageData);
            Assert.Null(cancelled.ProviderRequestId);
            Assert.Null(cancelled.ProviderCompletionId);
            R1AssertRecord(Assert.Single(records, r => r.ExecutionId == executionB), executionB, assignmentB, "SRE", 2);
            R1AssertRecord(Assert.Single(records, r => r.ExecutionId == executionC), executionC, assignmentC, "QAEngineer", 3);
            Assert.Equal(3, records.Select(r => r.RequestId).Distinct().Count());
            var financialRecords = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords();
            Assert.Equal(3, financialRecords.Count);
            foreach (var usage in records)
            {
                R1AssertFinancialRecord(Assert.Single(financialRecords, record => record.RequestId == usage.RequestId), usage);
            }
        }
        finally { a.Release(); b.Release(); timeout.Cancel(); }
    }

    private sealed class R1SseStream : Stream
    {
        private readonly System.Threading.Channels.Channel<byte[]> _chunks =
            System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        private byte[]? _current;
        private int _offset;
        public bool Disposed { get; private set; }
        public void Push(string chunk)
        {
            if (!_chunks.Writer.TryWrite(System.Text.Encoding.UTF8.GetBytes(chunk)))
                throw new InvalidOperationException("Stream is closed.");
        }
        public void Finish() => _chunks.Writer.TryComplete();
        public void Fail(Exception exception) => _chunks.Writer.TryComplete(exception);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            await ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (_current is null || _offset == _current.Length)
            {
                if (!await _chunks.Reader.WaitToReadAsync(cancellationToken)) return 0;
                if (!_chunks.Reader.TryRead(out _current)) continue;
                _offset = 0;
            }
            var count = Math.Min(buffer.Length, _current.Length - _offset);
            _current.AsMemory(_offset, count).CopyTo(buffer);
            _offset += count;
            return count;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { Disposed = true; Finish(); }
            base.Dispose(disposing);
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static string R1StreamContent(string marker) => "data: " + System.Text.Json.JsonSerializer.Serialize(new
    {
        id = "completion_stream_" + marker, @object = "chat.completion.chunk", created = 1767225600,
        model = "gpt-6-luna", service_tier = "default",
        choices = new[] { new { index = 0, delta = new { content = marker }, finish_reason = (string?)null } }
    }) + "\n\n";

    private static string R1StreamUsage(int number) => "data: " + System.Text.Json.JsonSerializer.Serialize(new
    {
        id = "completion_stream_" + number, @object = "chat.completion.chunk", created = 1767225600,
        model = "gpt-6-luna", service_tier = "default", choices = Array.Empty<object>(),
        usage = new { prompt_tokens = 10_000 * number, completion_tokens = 1_000 * number,
            total_tokens = 11_000 * number, prompt_tokens_details = new { cached_tokens = 4_000 * number },
            completion_tokens_details = new { reasoning_tokens = 300 * number } }
    }) + "\n\ndata: [DONE]\n\n";

    [Fact]
    public async Task R1_InterleavedStreamsRecordIndependentBillingEvidence()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var streamA = new R1SseStream();
        using var streamB = new R1SseStream();
        transport.SetRawResponseFactory((_, body, _) =>
        {
            var marker = R1Marker(body);
            var stream = marker switch { "R1-A" => streamA, "R1-B" => streamB, _ => throw new InvalidOperationException("Unexpected stream.") };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
            response.Headers.TryAddWithoutValidation("x-request-id", marker == "R1-A" ? "req_stream_a" : "req_stream_b");
            return Task.FromResult(response);
        });
        await using var factory = CreateFactory(transport);
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var executionA = Guid.NewGuid(); var assignmentA = Guid.NewGuid();
        var executionB = Guid.NewGuid(); var assignmentB = Guid.NewGuid();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var initialA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var middleA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var middleB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<string> ConsumeAsync(string employee, string marker, Guid execution, Guid assignment,
            TaskCompletionSource<bool> initial, TaskCompletionSource<bool> middle)
        {
            using var scope = context.BeginScope(execution, assignment);
            var text = new System.Text.StringBuilder();
            await foreach (var update in factory.Services.GetRequiredKeyedService<IChatClient>(employee).GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, marker)], cancellationToken: timeout.Token))
            {
                foreach (var content in update.Contents.OfType<TextContent>())
                {
                    text.Append(content.Text);
                    if (content.Text.EndsWith("initial", StringComparison.Ordinal)) initial.TrySetResult(true);
                    if (content.Text.EndsWith("middle", StringComparison.Ordinal)) middle.TrySetResult(true);
                }
            }
            return text.ToString();
        }
        try
        {
            var taskA = ConsumeAsync("CTO", "R1-A", executionA, assignmentA, initialA, middleA);
            streamA.Push(R1StreamContent("A-initial"));
            await initialA.Task.WaitAsync(timeout.Token);
            var taskB = ConsumeAsync("SRE", "R1-B", executionB, assignmentB, initialB, middleB);
            streamB.Push(R1StreamContent("B-initial"));
            await initialB.Task.WaitAsync(timeout.Token);
            Assert.False(taskA.IsCompleted); Assert.False(taskB.IsCompleted);
            streamA.Push(R1StreamContent("A-middle")); await middleA.Task.WaitAsync(timeout.Token);
            streamB.Push(R1StreamContent("B-middle")); await middleB.Task.WaitAsync(timeout.Token);
            streamB.Push(R1StreamUsage(2)); streamB.Finish();
            Assert.Equal("B-initialB-middle", await taskB.WaitAsync(timeout.Token));
            Assert.False(taskA.IsCompleted);
            Assert.Single(recorder.GetRecords());
            streamA.Push(R1StreamUsage(1)); streamA.Finish();
            Assert.Equal("A-initialA-middle", await taskA.WaitAsync(timeout.Token));
            var records = recorder.GetRecords();
            Assert.Equal(2, transport.SendCount); Assert.Equal(2, records.Count);
            var a = Assert.Single(records, r => r.ExecutionId == executionA);
            var b = Assert.Single(records, r => r.ExecutionId == executionB);
            Assert.NotEqual(a.RequestId, b.RequestId);
            foreach (var (record, assignment, employee, number, requestId) in new[]
            {
                (a, assignmentA, "CTO", 1, "req_stream_a"), (b, assignmentB, "SRE", 2, "req_stream_b")
            })
            {
                Assert.Equal(assignment, record.AssignmentId); Assert.Equal(employee, record.AgentName);
                Assert.Equal(SyntheticIntegrationTestHost.ExpectedEmployee(employee), record.EmployeeIdentity);
                Assert.Equal(requestId, record.ProviderRequestId); Assert.True(record.IsStreaming);
                Assert.Equal(UsageExecutionStatus.Completed, record.Status);
                Assert.Equal(10_000 * number, record.InputTokens); Assert.Equal(1_000 * number, record.OutputTokens);
                Assert.Equal(4_000 * number, record.CachedInputTokens); Assert.Equal(300 * number, record.ReasoningTokens);
                Assert.Equal(BillingEvidenceStatus.Available, record.MetadataEvidence?.MetadataStatus);
                Assert.True(record.MetadataEvidence?.StreamCompletedSuccessfully);
                Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
            }
            var financialRecords = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords();
            Assert.Equal(2, financialRecords.Count);
            foreach (var usage in records)
            {
                R1AssertFinancialRecord(Assert.Single(financialRecords, record => record.RequestId == usage.RequestId), usage);
            }
            Assert.True(streamA.Disposed); Assert.True(streamB.Disposed);
        }
        finally { streamA.Finish(); streamB.Finish(); timeout.Cancel(); }
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("fail")]
    [InlineData("dispose")]
    [InlineData("ambiguous")]
    public async Task R1_ConcurrentStreamingVariantsDoNotContaminateValidStream(string scenario)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var streamA = new R1SseStream();
        using var streamB = new R1SseStream();
        transport.SetRawResponseFactory((_, body, _) =>
        {
            var marker = R1Marker(body);
            var stream = marker switch { "R1-A" => streamA, "R1-B" => streamB, _ => throw new InvalidOperationException("Unexpected stream.") };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
            response.Headers.TryAddWithoutValidation("x-request-id", marker == "R1-A" ? "req_variant_a" : "req_variant_b");
            return Task.FromResult(response);
        });
        await using var factory = CreateFactory(transport);
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var executionA = Guid.NewGuid(); var assignmentA = Guid.NewGuid();
        var executionB = Guid.NewGuid(); var assignmentB = Guid.NewGuid();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var cancelA = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var initialA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task ConsumeAAsync()
        {
            using var scope = context.BeginScope(executionA, assignmentA);
            await foreach (var update in factory.Services.GetRequiredKeyedService<IChatClient>("CTO").GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "R1-A")], cancellationToken: cancelA.Token))
            {
                if (update.Contents.OfType<TextContent>().Any(content => content.Text == "A-initial"))
                {
                    initialA.TrySetResult(true);
                    await releaseA.Task.WaitAsync(timeout.Token);
                    if (scenario == "dispose") break;
                }
            }
        }
        async Task ConsumeBAsync()
        {
            using var scope = context.BeginScope(executionB, assignmentB);
            await foreach (var update in factory.Services.GetRequiredKeyedService<IChatClient>("SRE").GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "R1-B")], cancellationToken: timeout.Token))
            {
                if (update.Contents.OfType<TextContent>().Any(content => content.Text == "B-initial")) initialB.TrySetResult(true);
            }
        }
        try
        {
            var taskA = ConsumeAAsync(); streamA.Push(R1StreamContent("A-initial"));
            await initialA.Task.WaitAsync(timeout.Token);
            var taskB = ConsumeBAsync(); streamB.Push(R1StreamContent("B-initial"));
            await initialB.Task.WaitAsync(timeout.Token);
            Assert.False(taskA.IsCompleted); Assert.False(taskB.IsCompleted);
            if (scenario == "cancel") cancelA.Cancel();
            if (scenario == "fail") streamA.Fail(new IOException("Synthetic stream failure."));
            if (scenario == "ambiguous")
            {
                streamA.Push(R1StreamUsage(1).Replace("data: [DONE]\n\n", string.Empty, StringComparison.Ordinal));
                streamA.Push(R1StreamUsage(2));
                streamA.Finish();
            }
            releaseA.TrySetResult(true);
            if (scenario == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await taskA.WaitAsync(timeout.Token));
            else if (scenario == "fail") Assert.NotNull(await Record.ExceptionAsync(async () => await taskA.WaitAsync(timeout.Token)));
            else await taskA.WaitAsync(timeout.Token);
            Assert.False(taskB.IsCompleted);
            streamB.Push(R1StreamUsage(2)); streamB.Finish();
            await taskB.WaitAsync(timeout.Token);
            var records = recorder.GetRecords();
            Assert.Equal(2, transport.SendCount); Assert.Equal(2, records.Count);
            var a = Assert.Single(records, r => r.ExecutionId == executionA);
            var b = Assert.Single(records, r => r.ExecutionId == executionB);
            Assert.NotEqual(a.RequestId, b.RequestId);
            Assert.Equal(assignmentA, a.AssignmentId); Assert.Equal("CTO", a.AgentName); Assert.Equal("synthetic-employee-cto", a.EmployeeIdentity);
            Assert.Equal(assignmentB, b.AssignmentId); Assert.Equal("SRE", b.AgentName); Assert.Equal("synthetic-employee-sre", b.EmployeeIdentity);
            Assert.Equal("req_variant_a", a.ProviderRequestId); Assert.Equal("req_variant_b", b.ProviderRequestId);
            Assert.True(a.IsStreaming); Assert.True(b.IsStreaming);
            Assert.Equal(UsageExecutionStatus.Completed, b.Status);
            Assert.Equal(20_000, b.InputTokens); Assert.Equal(2_000, b.OutputTokens);
            Assert.Equal(8_000, b.CachedInputTokens); Assert.Equal(600, b.ReasoningTokens);
            Assert.True(b.MetadataEvidence?.StreamCompletedSuccessfully);
            Assert.Equal(BillingEvidenceStatus.Available, b.MetadataEvidence?.MetadataStatus);
            Assert.Equal(BillingEvidenceStatus.Unavailable, b.MetadataEvidence?.StreamingTerminalStatus);
            Assert.Equal(scenario switch { "cancel" => UsageExecutionStatus.Cancelled, "fail" => UsageExecutionStatus.Failed,
                "dispose" => UsageExecutionStatus.Incomplete, _ => UsageExecutionStatus.Completed }, a.Status);
            Assert.Equal(scenario == "ambiguous", a.MetadataEvidence?.StreamCompletedSuccessfully);
            Assert.Equal(BillingEvidenceStatus.Unavailable, a.MetadataEvidence?.StreamingTerminalStatus);
            Assert.False(a.HasUsageData);
            Assert.Equal(scenario == "ambiguous" ? BillingEvidenceStatus.Ambiguous : BillingEvidenceStatus.Missing, a.MetadataEvidence?.MetadataStatus);
            var financialRecords = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords();
            Assert.Equal(2, financialRecords.Count);
            foreach (var usage in records)
            {
                R1AssertFinancialRecord(Assert.Single(financialRecords, record => record.RequestId == usage.RequestId), usage);
            }
            Assert.True(streamA.Disposed); Assert.True(streamB.Disposed);
        }
        finally { releaseA.TrySetResult(true); streamA.Finish(); streamB.Finish(); timeout.Cancel(); }
    }

    [Fact]
    public async Task R2_CONC_001_SameClientOverlappingRequestsRemainCorrelated()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
            Task.FromResult(CreateSpecificResponse(body)));
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        using var client = new UsageTrackingChatClient(
            CreateClient(transport),
            recorder,
            context,
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            requestedProcessingTier: "Standard");

        var taskA = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-A")],
            cancellationToken: TestContext.Current.CancellationToken);
        var taskB = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);

        var responses = await Task.WhenAll(taskA, taskB);
        Assert.Equal(2, transport.SendCount);

        var responseA = responses[0];
        var responseB = responses[1];
        Assert.Equal(10_000, responseA.Usage?.InputTokenCount);
        Assert.Equal(1_000, responseA.Usage?.OutputTokenCount);
        Assert.Equal(20_000, responseB.Usage?.InputTokenCount);
        Assert.Equal(2_000, responseB.Usage?.OutputTokenCount);
        Assert.Equal(2, recorder.GetRecords().Count);
        Assert.Equal(2, recorder.GetRecords().Select(record => record.RequestId).Distinct().Count());
        Assert.Contains(recorder.GetRecords(), record => record.InputTokens == 10_000 && record.OutputTokens == 1_000);
        Assert.Contains(recorder.GetRecords(), record => record.InputTokens == 20_000 && record.OutputTokens == 2_000);
    }

    [Fact]
    public async Task R2_CONC_002_DifferentEmployeeClientsPreserveEmployeeAndUsage()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
            Task.FromResult(CreateSpecificResponse(body)));
        await using var factory = CreateFactory(transport);

        var cto = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var sre = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        var ctoTask = cto.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-A")],
            cancellationToken: TestContext.Current.CancellationToken);
        var sreTask = sre.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);

        await Task.WhenAll(ctoTask, sreTask);
        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(2, records.Count);
        Assert.Contains(records, record => record.AgentName == "CTO" && record.InputTokens == 10_000);
        Assert.Contains(records, record => record.AgentName == "SRE" && record.InputTokens == 20_000);
        Assert.Equal(2, records.Select(record => record.RequestId).Distinct().Count());
    }

    [Fact]
    public async Task R2_CONC_003_OutOfOrderCompletionKeepsMetadataSeparated()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var releaseA = new SyntheticRequestCheckpoint();
        using var enterA = new SyntheticRequestCheckpoint();
        using var enterB = new SyntheticRequestCheckpoint();

        transport.SetRequestSpecificResponseFactory(async (_, body, cancellationToken) =>
        {
            if (SyntheticOpenAIBillingTransport.MatchUserMarker(body, "marker-A", "marker-B") == "marker-A")
            {
                await enterA.EnterAndWaitAsync(cancellationToken);
                await releaseA.WaitUntilReleasedAsync(cancellationToken);
            }
            else
            {
                await enterB.EnterAndWaitAsync(cancellationToken);
            }

            return CreateSpecificResponse(body);
        });

        using var client = CreateClient(transport);
        var taskA = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-A")],
            cancellationToken: TestContext.Current.CancellationToken);
        await enterA.WaitUntilEnteredAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        enterA.Release();

        var taskB = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);
        await enterB.WaitUntilEnteredAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        enterB.Release();
        var responseB = await taskB.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        Assert.Equal(20_000, responseB.Usage?.InputTokenCount);

        releaseA.Release();
        var responseA = await taskA.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        Assert.Equal(10_000, responseA.Usage?.InputTokenCount);
    }

    [Fact]
    public async Task R2_CONC_004_ConcurrentStreamingRequestsAccumulateIndependently()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
        {
            var isA = SyntheticOpenAIBillingTransport.MatchUserMarker(body, "marker-A", "marker-B") == "marker-A";
            var fixture = BuildStreamingUsageFixture(isA ? 10_000 : 20_000, isA ? 1_000 : 2_000);
            return Task.FromResult(new SyntheticBillingResponse(
                fixture,
                "text/event-stream",
                HttpStatusCode.OK,
                isA ? "req_concurrent_stream_a" : "req_concurrent_stream_b"));
        });

        using var client = CreateClient(transport);
        var taskA = CollectStreamingAsync(client, "marker-A");
        var taskB = CollectStreamingAsync(client, "marker-B");
        var usages = await Task.WhenAll(taskA, taskB);
        var usageA = usages[0];
        var usageB = usages[1];

        Assert.Equal(10_000, usageA.InputTokenCount);
        Assert.Equal(1_000, usageA.OutputTokenCount);
        Assert.Equal(20_000, usageB.InputTokenCount);
        Assert.Equal(2_000, usageB.OutputTokenCount);
    }

    [Fact]
    public async Task R2_CONC_005_OneFailedRequestDoesNotContaminateSuccess()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
        {
            if (SyntheticOpenAIBillingTransport.MatchUserMarker(body, "marker-failed", "marker-B") == "marker-failed")
            {
                return Task.FromResult(new SyntheticBillingResponse(
                    "{\"error\":{\"message\":\"synthetic failure\"}}",
                    "application/json",
                    HttpStatusCode.BadGateway,
                    "req_failed"));
            }

            return Task.FromResult(CreateSpecificResponse(body));
        });
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var failedTask = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-failed")],
            cancellationToken: TestContext.Current.CancellationToken);
        var successTask = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<Exception>(async () => await failedTask);
        var success = await successTask;
        Assert.Equal(20_000, success.Usage?.InputTokenCount);

        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(2, records.Count);
        var failed = Assert.Single(records, record => record.Status == UsageExecutionStatus.Failed);
        Assert.False(failed.HasUsageData);
        var successful = Assert.Single(records, record => record.Status == UsageExecutionStatus.Completed);
        Assert.Equal(20_000, successful.InputTokens);
        Assert.Equal(2_000, successful.OutputTokens);
    }

    private static SyntheticBillingResponse CreateSpecificResponse(string body)
    {
        var marker = SyntheticOpenAIBillingTransport.MatchUserMarker(body, "marker-A", "marker-B");
        if (marker == "marker-A")
        {
            return new SyntheticBillingResponse(
                OpenAIBillingResponseFixtures.ConcurrentUsageFixture(
                    "marker-A", "req_concurrent_a", 10_000, 1_000, 11_000, 4_000, 300),
                "application/json",
                HttpStatusCode.OK,
                "req_concurrent_a");
        }

        if (marker == "marker-B")
        {
            return new SyntheticBillingResponse(
                OpenAIBillingResponseFixtures.ConcurrentUsageFixture(
                    "marker-B", "req_concurrent_b", 20_000, 2_000, 22_000, 8_000, 600),
                "application/json",
                HttpStatusCode.OK,
                "req_concurrent_b");
        }

        throw new InvalidOperationException("Unexpected concurrent synthetic request marker.");
    }

    private static string BuildStreamingUsageFixture(int input, int output)
    {
        var usage = new
        {
            prompt_tokens = input,
            completion_tokens = output,
            total_tokens = input + output,
            prompt_tokens_details = new { cached_tokens = input / 2 },
            completion_tokens_details = new { reasoning_tokens = input == 10_000 ? 300 : 600 }
        };
        var content = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = "chatcmpl-concurrent-stream",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            choices = new[]
            {
                new
                {
                    index = 0,
                    delta = new { content = "stream" },
                    finish_reason = (string?)null
                }
            }
        });
        var usageJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = "chatcmpl-concurrent-stream",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            choices = Array.Empty<object>(),
            usage
        });
        return $"data: {content}\n\ndata: {usageJson}\n\ndata: [DONE]\n\n";
    }

    private static async Task<UsageDetails> CollectStreamingAsync(IChatClient client, string marker)
    {
        UsageDetails? usage = null;
        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, marker)],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            foreach (var content in update.Contents)
            {
                if (content is UsageContent usageContent)
                {
                    usage = usageContent.Details;
                }
            }
        }

        return Assert.IsAssignableFrom<UsageDetails>(usage);
    }
}
