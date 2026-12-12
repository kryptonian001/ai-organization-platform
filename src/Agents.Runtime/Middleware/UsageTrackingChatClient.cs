using System.Diagnostics;
using System.Runtime.CompilerServices;
using Agents.Runtime.Context;
using Microsoft.Extensions.AI;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Usage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Financial;
using Organization.Contracts.Security;

namespace Agents.Runtime.Middleware;

public sealed class UsageTrackingChatClient(
    IChatClient innerClient,
    IUsageRecorder recorder,
    UsageExecutionContext executionContext,
    string agentName,
    string provider,
    string defaultModel,
    ILogger<UsageTrackingChatClient>? logger = null,
    StreamingUsageAggregationMode streamingMode =
    StreamingUsageAggregationMode.SingleReportOnly,
    string? requestedProcessingTier = null,
    IProviderRequestAuthorizationContext? authorizationContext = null,
    OutputTokenLimitPolicy? outputTokenLimitPolicy = null,
    TimeProvider? timeProvider = null,
    ProviderRequestPolicy? requestPolicy = null,
    IProviderRequestPolicyEvaluator? policyEvaluator = null)
    : DelegatingChatClient(innerClient)
{    
    private readonly ILogger<UsageTrackingChatClient> _logger = logger ?? NullLogger<UsageTrackingChatClient>.Instance;
    public override async Task<ChatResponse>
        GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var context = executionContext.Current;

        UsageDetails? usage = null;
        string? actualModel = null; 
        string? actualProcessingTier = null;
        string? errorType = null;

        var status = UsageExecutionStatus.Failed;

        try
        {
            var authorization = CreateAuthorization(
                requestId,
                context,
                options,
                isStreaming: false);

            using var authorizationScope =
                authorization is null
                    ? null
                    : authorizationContext!.BeginScope(authorization);

            var response = await base.GetResponseAsync(
                messages,
                options,
                cancellationToken);

            usage = response.Usage;
            actualModel = response.ModelId;

            actualProcessingTier =  ReadProcessingTier(response.AdditionalProperties);

            status = UsageExecutionStatus.Completed;

            return response;
        }
        catch (OperationCanceledException exception)
        {
            status = UsageExecutionStatus.Cancelled;
            errorType = exception.GetType().Name;

            throw;
        }
        catch (Exception exception)
        {
            errorType = exception.GetType().Name;

            throw;
        }
        finally
        {
            stopwatch.Stop();

            RecordUsage(
                requestId,
                context,
                options?.ModelId ?? defaultModel,
                actualModel,
                usage,
                startedAt,
                stopwatch.Elapsed,
                status,
                errorType,
                false,
                actualProcessingTier);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var context = executionContext.Current;
        var accumulator = new StreamingUsageAccumulator(streamingMode);
        var tierAccumulator = new StreamingProcessingTierAccumulator();

        UsageDetails? usage = null;
        string? actualModel = null;
        string? errorType = null;

        var status = UsageExecutionStatus.Incomplete;

        IAsyncEnumerator<ChatResponseUpdate>? enumerator
            = null;
        Exception? primaryException = null;
        ProviderRequestAuthorization? authorization = null;

        try
        {
            try
            {
                enumerator = base
                    .GetStreamingResponseAsync(
                        messages,
                        options,
                        cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);

                authorization = CreateAuthorization(
                    requestId,
                    context,
                    options,
                    isStreaming: true);
            }
            catch (OperationCanceledException exception)
            {
                primaryException = exception;

                status = UsageExecutionStatus.Cancelled;
                errorType = exception.GetType().Name;

                throw;
            }
            catch (Exception exception)
            {
                primaryException = exception;

                status = UsageExecutionStatus.Failed;
                errorType = exception.GetType().Name;

                throw;
            }

            while (true)
            {
                ChatResponseUpdate update;

                try
                {
                    bool hasNext;

                    if (authorization is not null)
                    {
                        using var authorizationScope =
                            authorizationContext!.BeginScope(authorization);

                        // Issue the authorization only for the initial advancement.
                        // Subsequent advances must not receive another authorization.
                        authorization = null;

                        hasNext = await enumerator.MoveNextAsync();
                    }
                    else
                    {
                        hasNext = await enumerator.MoveNextAsync();
                    }

                    if (!hasNext)
                    {
                        status =
                            UsageExecutionStatus.Completed;

                        break;
                    }

                    update = enumerator.Current;

                    actualModel =
                        update.ModelId ?? actualModel;

                    tierAccumulator.Add(
                        ReadProcessingTier(
                            update.AdditionalProperties));

                    foreach (var content in update.Contents)
                    {
                        if (content is UsageContent
                            usageContent)
                        {
                            var wasAmbiguous = accumulator.IsAmbiguous;
                            accumulator.Add(usageContent.Details);
                            usage = accumulator.Usage;

                            if (!wasAmbiguous && accumulator.IsAmbiguous)
                            {
                                _logger.LogWarning(
                                    "Multiple streaming usage reports received in SingleReportOnly mode; usage is unknown. RequestId: {RequestId}",
                                    requestId);
                            }
                        }
                    }
                }
                catch (OperationCanceledException exception)
                {
                    primaryException = exception;

                    status = UsageExecutionStatus.Cancelled;
                    errorType = exception.GetType().Name;

                    throw;
                }
                catch (Exception exception)
                {
                    primaryException = exception;

                    status = UsageExecutionStatus.Failed;
                    errorType = exception.GetType().Name;

                    throw;
                }

                yield return update;
            }
        }
        finally
        {
            try
            {
                if (enumerator is not null)
                {
                    await enumerator.DisposeAsync();
                }
            }
            catch (Exception exception)
            {
                if (primaryException is not null)
                {
                    _logger.LogError(
                        "Stream disposal failed after a " +
                        "primary provider exception. " +
                        "RequestId: {RequestId}, " +
                        "ErrorType: {ErrorType}",
                        requestId,
                        exception.GetType().Name);

                    // Preserve the original exception.
                }
                else
                {
                    status =
                        exception is OperationCanceledException
                            ? UsageExecutionStatus.Cancelled
                            : UsageExecutionStatus.Failed;

                    errorType = exception.GetType().Name;

                    throw;
                }
            }
            finally
            {
                stopwatch.Stop();

                RecordUsage(
                    requestId,
                    context,
                    options?.ModelId ?? defaultModel,
                    actualModel,
                    usage,
                    startedAt,
                    stopwatch.Elapsed,
                    status,
                    errorType,
                    true,
                    tierAccumulator.ProcessingTier);
            }
        }
    }

    private void RecordUsage(
        Guid requestId,
        UsageExecutionContext.ContextState? context,
        string requestedModel,
        string? actualModel,
        UsageDetails? usage,
        DateTimeOffset startedAt,
        TimeSpan duration,
        UsageExecutionStatus status,
        string? errorType,
        bool isStreaming,
        string? actualProcessingTier)
    {
        var record = new TokenUsageRecord(
            RequestId: requestId,
            ExecutionId: context?.ExecutionId,
            AssignmentId: context?.AssignmentId,
            AgentName: agentName,
            Provider: provider,
            RequestedModel: requestedModel,
            ActualModel: actualModel,
            InputTokens: usage?.InputTokenCount,
            OutputTokens: usage?.OutputTokenCount,
            TotalTokens: usage?.TotalTokenCount,
            CachedInputTokens:
                usage?.CachedInputTokenCount,
            StartedAt: startedAt,
            CompletedAt: DateTimeOffset.UtcNow,
            Duration: duration,
            Status: status,
            ErrorType: errorType,
            IsStreaming: isStreaming,
            RequestedProcessingTier: requestedProcessingTier,
            ActualProcessingTier: actualProcessingTier);

        try
        {
            recorder.Record(record);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                "Usage recording failed. " +
                "RequestId: {RequestId}, " +
                "ExecutionId: {ExecutionId}, " +
                "Agent: {AgentName}, " +
                "ErrorType: {ErrorType}",
                record.RequestId,
                record.ExecutionId,
                record.AgentName,
                exception.GetType().Name);

            if (status is UsageExecutionStatus.Completed
                or UsageExecutionStatus.Incomplete)
            {
                throw new UsageRecordingException(
                    "The AI request completed or ended, " +
                    "but its usage could not be recorded.",
                    exception);
            }

            // An existing provider failure or cancellation
            // must remain the primary exception.
        }
    }

    private static string? ReadProcessingTier(
    AdditionalPropertiesDictionary? properties)
    {
        if (properties is not null
            && properties.TryGetValue(
                ProviderUsageMetadata.ActualProcessingTier,
                out var value)
            && value is string tier
            && !string.IsNullOrWhiteSpace(tier))
        {
            return tier;
        }

        return null;
    }

    private ProviderRequestAuthorization? CreateAuthorization(
        Guid requestId,
        UsageExecutionContext.ContextState? context,
        ChatOptions? options,
        bool isStreaming)
    {
        if (authorizationContext is null)
        {
            if (requestPolicy is not null ||
                policyEvaluator is not null)
            {
                throw new InvalidOperationException(
                    "Provider authorization context is missing.");
            }

            return null;
        }

        if (outputTokenLimitPolicy is null ||
            timeProvider is null ||
            requestPolicy is null ||
            policyEvaluator is null ||
            string.IsNullOrWhiteSpace(requestedProcessingTier))
        {
            throw new InvalidOperationException(
                "Provider authorization is incorrectly configured.");
        }

        var maximumOutputTokens =
            outputTokenLimitPolicy.Resolve(
                options?.MaxOutputTokens);

        var now = timeProvider.GetUtcNow();

        var authorization = new ProviderRequestAuthorization(
            RequestId: requestId,
            ExecutionId: context?.ExecutionId,
            AssignmentId: context?.AssignmentId,
            AgentName: agentName,
            Provider: provider,
            Model: defaultModel,
            ProcessingTier: requestedProcessingTier,
            MaximumOutputTokens: maximumOutputTokens,
            IsStreaming: isStreaming,
            IssuedAt: now,
            ExpiresAt: now.Add(
                requestPolicy.MaximumAuthorizationLifetime));

        policyEvaluator.Validate(authorization);

        return authorization;
    }
}