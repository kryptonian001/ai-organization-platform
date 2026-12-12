using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Contracts.Usage;

namespace AgentEvaluationTests.Usage;

public sealed class InputBoundUsageAcceptanceTests
{
    [Theory]
    [InlineData(false, InputTokenBoundStatus.Unverified, 1024L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(true, InputTokenBoundStatus.Unverified, 1024L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(false, InputTokenBoundStatus.Unsupported, 1024L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(true, InputTokenBoundStatus.Unsupported, 1024L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(false, InputTokenBoundStatus.Invalid, 1024L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(true, InputTokenBoundStatus.Invalid, 1024L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(false, InputTokenBoundStatus.Verified, null, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(true, InputTokenBoundStatus.Verified, null, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(false, InputTokenBoundStatus.Verified, 0L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(true, InputTokenBoundStatus.Verified, 0L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(false, InputTokenBoundStatus.Verified, -1L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(true, InputTokenBoundStatus.Verified, -1L, "evidence", "A verified input-token bound is unavailable.")]
    [InlineData(false, InputTokenBoundStatus.Verified, 1024L, null, "A verified input-token bound is unavailable.")]
    [InlineData(true, InputTokenBoundStatus.Verified, 1024L, null, "A verified input-token bound is unavailable.")]
    [InlineData(false, InputTokenBoundStatus.Verified, 16385L, "evidence", "Input-token bound exceeds trusted request policy.")]
    [InlineData(true, InputTokenBoundStatus.Verified, 16385L, "evidence", "Input-token bound exceeds trusted request policy.")]
    public async Task RejectionRecordsCorrelatedFailureWithoutSendingOrConsuming(
        bool streaming, InputTokenBoundStatus boundStatus, long? count,
        string? evidence, string reason)
    {
        var bound = new InputTokenBound(boundStatus, count, "Synthetic", evidence, null);
        await using var factory = new AcceptanceFactory(bound);
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var services = factory.Services;
        var usageContext = services.GetRequiredService<UsageExecutionContext>();
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");
        Exception? exception;
        var updates = 0;

        using (usageContext.BeginScope(executionId, assignmentId))
        {
            exception = await Record.ExceptionAsync(() => Invoke(
                client, streaming, () => updates++, TestContext.Current.CancellationToken));
        }

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal($"Provider request rejected: {reason}", rejection.Message);
        Assert.Equal(0, updates);
        Assert.Null(usageContext.Current);
        AssertOutcome(factory, exception, executionId, assignmentId, streaming, UsageExecutionStatus.Failed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedRejectionsHaveDistinctCorrelatedRequestIds(bool streaming)
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Unverified, 1024, "Synthetic", "evidence", null);
        await using var factory = new AcceptanceFactory(bound);
        var services = factory.Services;
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");
        var usageContext = services.GetRequiredService<UsageExecutionContext>();
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var updates = 0;
        using (usageContext.BeginScope(executionId, assignmentId))
        {
            for (var i = 0; i < 2; i++)
            {
                var exception = await Record.ExceptionAsync(() => Invoke(
                    client, streaming, () => updates++, TestContext.Current.CancellationToken));
                Assert.NotNull(exception);
                Assert.NotNull(FindException<ProviderRequestRejectedException>(exception));
            }
        }

        var records = services.GetRequiredService<IUsageRecorder>().GetRecords();
        var context = services.GetRequiredService<ObservedAuthorizationContext>();
        Assert.Equal(2, records.Count);
        Assert.NotEqual(records[0].RequestId, records[1].RequestId);
        Assert.Equal(records.Select(x => x.RequestId), context.Authorizations.Select(x => x.RequestId));
        Assert.All(records, record =>
        {
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Equal(assignmentId, record.AssignmentId);
            Assert.Equal(UsageExecutionStatus.Failed, record.Status);
            Assert.Equal(streaming, record.IsStreaming);
            Assert.False(record.HasUsageData);
        });
        Assert.Equal(2, services.GetRequiredService<ObservedCalculator>().Calls);
        Assert.Equal(2, context.DisposedScopes);
        Assert.Equal(0, context.ConsumeCalls);
        Assert.Null(context.Current);
        Assert.Null(usageContext.Current);
        Assert.Equal(0, updates);
        Assert.Equal(0, factory.Terminal.RequestCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CalculatorExceptionIsPreservedInSdkExceptionChain(bool streaming)
    {
        var original = new InvalidOperationException("Synthetic calculator failure");
        var bound = new InputTokenBound(InputTokenBoundStatus.Verified, 1024, "Synthetic", "evidence", null);
        await using var factory = new AcceptanceFactory(bound, calculatorException: original);
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var services = factory.Services;
        var usageContext = services.GetRequiredService<UsageExecutionContext>();
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");
        Exception? exception;
        var updates = 0;
        using (usageContext.BeginScope(executionId, assignmentId))
        {
            exception = await Record.ExceptionAsync(() => Invoke(
                client, streaming, () => updates++, TestContext.Current.CancellationToken));
        }

        Assert.NotNull(exception);
        Assert.Same(original, FindException<InvalidOperationException>(exception));
        Assert.Equal(0, updates);
        Assert.Null(usageContext.Current);
        AssertOutcome(factory, exception, executionId, assignmentId, streaming, UsageExecutionStatus.Failed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterBoundCalculationRecordsCorrelatedCancellationWithoutSendingOrConsuming(
        bool streaming)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var bound = new InputTokenBound(InputTokenBoundStatus.Verified, 1024, "Synthetic", "evidence", null);
        await using var factory = new AcceptanceFactory(bound, cancellation);
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var services = factory.Services;
        var usageContext = services.GetRequiredService<UsageExecutionContext>();
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");
        Exception? exception;
        var updates = 0;

        using (usageContext.BeginScope(executionId, assignmentId))
        {
            exception = await Record.ExceptionAsync(() => Invoke(
                client, streaming, () => updates++, cancellation.Token));
        }

        Assert.NotNull(exception);
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.True(cancellation.IsCancellationRequested);
        Assert.True(services.GetRequiredService<ObservedCalculator>().CancelledDuringCalculation);
        Assert.Equal(0, updates);
        Assert.Null(usageContext.Current);
        AssertOutcome(factory, exception, executionId, assignmentId, streaming, UsageExecutionStatus.Cancelled);
    }

    private static async Task Invoke(IChatClient client, bool streaming, Action onUpdate, CancellationToken token)
    {
        ChatMessage[] messages = [new(ChatRole.User, "Synthetic input-bound usage test.")];
        if (!streaming)
        {
            await client.GetResponseAsync(messages, cancellationToken: token);
            return;
        }

        await foreach (var update in client.GetStreamingResponseAsync(messages, cancellationToken: token))
        {
            onUpdate();
        }
    }

    private static void AssertOutcome(
        AcceptanceFactory factory, Exception exception, Guid executionId, Guid assignmentId,
        bool streaming, UsageExecutionStatus status)
    {
        var services = factory.Services;
        var recorder = services.GetRequiredService<IUsageRecorder>();
        var record = Assert.Single(recorder.GetRecords());
        var context = services.GetRequiredService<ObservedAuthorizationContext>();
        var calculator = services.GetRequiredService<ObservedCalculator>();
        var authorization = Assert.Single(context.Authorizations);

        Assert.NotEqual(Guid.Empty, record.RequestId);
        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Equal("CTO", record.AgentName);
        Assert.Equal("OpenAI", record.Provider);
        Assert.Equal("gpt-6-luna", record.RequestedModel);
        Assert.Equal("Standard", record.RequestedProcessingTier);
        Assert.Null(record.ActualModel);
        Assert.Null(record.ActualProcessingTier);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
        Assert.False(record.HasUsageData);
        Assert.False(record.HasCompleteTokenCounts);
        Assert.Equal(status, record.Status);
        Assert.Equal(exception.GetType().Name, record.ErrorType);
        Assert.Equal(streaming, record.IsStreaming);
        Assert.True(record.CompletedAt >= record.StartedAt);
        Assert.True(record.Duration >= TimeSpan.Zero);
        Assert.Equal(record.RequestId, authorization.RequestId);
        Assert.Equal(executionId, authorization.ExecutionId);
        Assert.Equal(assignmentId, authorization.AssignmentId);
        Assert.Equal("CTO", authorization.AgentName);
        Assert.Equal("OpenAI", authorization.Provider);
        Assert.Equal("gpt-6-luna", authorization.Model);
        Assert.Equal("Standard", authorization.ProcessingTier);
        Assert.Equal(streaming, authorization.IsStreaming);
        Assert.Equal(1, calculator.Calls);
        Assert.Equal(authorization, calculator.Authorization);
        Assert.Equal("OpenAI", calculator.Provider);
        Assert.Equal("gpt-6-luna", calculator.Model);
        Assert.True(calculator.PayloadLength > 0);
        Assert.Equal(0, context.ConsumeCalls);
        Assert.Equal(1, context.DisposedScopes);
        Assert.Null(context.Current);
        Assert.False(context.TryConsume(record.RequestId));
        Assert.Equal(0, factory.Terminal.RequestCount);
    }

    private static T? FindException<T>(Exception exception) where T : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is T match) return match;
        }
        return null;
    }

    private sealed class AcceptanceFactory(
        InputTokenBound bound, CancellationTokenSource? cancellation = null, Exception? calculatorException = null)
        : WebApplicationFactory<Program>
    {
        internal ExternalProviderRequestGuard Terminal { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            SyntheticIntegrationTestHost.Configure(
                builder, "Development", SyntheticIntegrationTestHost.CreateSettings(), Terminal);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IProviderRequestAuthorizationContext>();
                services.AddSingleton<ObservedAuthorizationContext>();
                services.AddSingleton<IProviderRequestAuthorizationContext>(sp =>
                    sp.GetRequiredService<ObservedAuthorizationContext>());
                services.RemoveAll<IInputTokenBoundCalculator>();
                services.AddSingleton(sp => new ObservedCalculator(
                    bound, sp.GetRequiredService<IProviderRequestAuthorizationContext>(), cancellation, calculatorException));
                services.AddSingleton<IInputTokenBoundCalculator>(sp => sp.GetRequiredService<ObservedCalculator>());
            });
        }
    }

    private sealed class ObservedAuthorizationContext(
        TimeProvider clock, IProviderRequestPolicyEvaluator evaluator) : IProviderRequestAuthorizationContext
    {
        private readonly ProviderRequestAuthorizationContext _inner = new(clock, evaluator);
        internal List<ProviderRequestAuthorization> Authorizations { get; } = [];
        internal int ConsumeCalls { get; private set; }
        internal int DisposedScopes { get; private set; }
        public ProviderRequestAuthorization? Current => _inner.Current;

        public IDisposable BeginScope(ProviderRequestAuthorization authorization)
        {
            var scope = _inner.BeginScope(authorization);
            Authorizations.Add(authorization);
            return new ObservedScope(scope, () => DisposedScopes++);
        }

        public bool TryConsume(Guid requestId)
        {
            ConsumeCalls++;
            return _inner.TryConsume(requestId);
        }
    }

    private sealed class ObservedScope(IDisposable inner, Action onDispose) : IDisposable
    {
        public void Dispose()
        {
            inner.Dispose();
            onDispose();
        }
    }

    private sealed class ObservedCalculator(
        InputTokenBound bound, IProviderRequestAuthorizationContext context,
        CancellationTokenSource? cancellation, Exception? calculatorException) : IInputTokenBoundCalculator
    {
        internal int Calls { get; private set; }
        internal bool CancelledDuringCalculation { get; private set; }
        internal ProviderRequestAuthorization? Authorization { get; private set; }
        internal string? Provider { get; private set; }
        internal string? Model { get; private set; }
        internal int PayloadLength { get; private set; }

        public InputTokenBound Calculate(string provider, string model, ReadOnlyMemory<byte> serializedRequest)
        {
            Calls++;
            Authorization = context.Current;
            Provider = provider;
            Model = model;
            PayloadLength = serializedRequest.Length;
            if (cancellation is not null)
            {
                cancellation.Cancel();
                CancelledDuringCalculation = cancellation.IsCancellationRequested;
            }
            if (calculatorException is not null) throw calculatorException;
            return bound;
        }
    }
}
