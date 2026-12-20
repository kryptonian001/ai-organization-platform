using System.Diagnostics;
using System.Runtime.CompilerServices;
using Agents.Runtime.Context;
using Microsoft.Extensions.AI;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Usage;
using Organization.Contracts.Financial;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Financial;
using Organization.Contracts.Security;
using Organization.Application.Interfaces.Runtime;

namespace Agents.Runtime.Middleware;

public sealed class UsageTrackingChatClient(
    IChatClient innerClient,
    IUsageRecorder recorder,
    IUsageExecutionContext executionContext,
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
    IProviderRequestPolicyEvaluator? policyEvaluator = null,
    IActualUsageCostCalculator? actualCostCalculator = null,
    IFinancialUsageRecorder? financialRecorder = null,
    string? pricingRegion = null,
    string? currency = null,
    string? organizationIdentity = null,
    string? employeeIdentity = null,
    ITrustedBudgetSettlementService? budgetSettlementService = null,
    IEmployeeExecutionContext? employeeExecutionContext = null)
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
        var startedAt = GetUtcNow();
        var stopwatch = Stopwatch.StartNew();

        var context = GetInvocationCorrelation();

        UsageDetails? usage = null;
        string? actualModel = null; 
        string? actualProcessingTier = null;
        string? providerRequestId = null;
        string? providerCompletionId = null;
        string? errorType = null;

        var status = UsageExecutionStatus.Failed;

        try
        {
            var authorization = CreateAuthorization(
                requestId,
                startedAt,
                context,
                options,
                isStreaming: false);

            using var authorizationScope =
                authorization is null
                    ? null
                    : authorizationContext!.BeginScope(authorization);

            ChatResponse response;
            try
            {
                response = await base.GetResponseAsync(
                    messages,
                    options,
                    cancellationToken);
            }
            finally
            {
                ReadProviderResponseMetadata(requestId, out providerRequestId);
            }

            usage = response.Usage;
            actualModel = response.ModelId;

            actualProcessingTier = ReadProcessingTier(response.AdditionalProperties);
            providerCompletionId = ReadStringProperty(
                response.AdditionalProperties,
                ProviderUsageMetadata.ProviderCompletionId);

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
                actualProcessingTier,
                providerRequestId,
                providerCompletionId,
                false);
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
        var startedAt = GetUtcNow();
        var stopwatch = Stopwatch.StartNew();
        var context = GetInvocationCorrelation();
        var accumulator = new StreamingUsageAccumulator(streamingMode);
        var tierAccumulator = new StreamingProcessingTierAccumulator();

        UsageDetails? usage = null;
        string? actualModel = null;
        string? actualProcessingTier = null;
        string? providerRequestId = null;
        string? providerCompletionId = null;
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
                    startedAt,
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

                        try
                        {
                            hasNext = await enumerator.MoveNextAsync();
                        }
                        finally
                        {
                            ReadProviderResponseMetadata(requestId, out providerRequestId);
                        }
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

                    actualProcessingTier =
                        ReadProcessingTier(update.AdditionalProperties)
                        ?? actualProcessingTier;

                    providerCompletionId =
                        ReadStringProperty(
                            update.AdditionalProperties,
                            ProviderUsageMetadata.ProviderCompletionId)
                        ?? providerCompletionId;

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
                    tierAccumulator.ProcessingTier,
                    providerRequestId,
                    providerCompletionId,
                    accumulator.IsAmbiguous);
            }
        }
    }

    private void RecordUsage(
        Guid requestId,
        UsageExecutionContextSnapshot context,
        string requestedModel,
        string? actualModel,
        UsageDetails? usage,
        DateTimeOffset startedAt,
        TimeSpan duration,
        UsageExecutionStatus status,
        string? errorType,
        bool isStreaming,
        string? actualProcessingTier,
        string? providerRequestId,
        string? providerCompletionId,
        bool usageAmbiguous)
    {
        var record = new TokenUsageRecord(
            RequestId: requestId,
            ExecutionId: context.ExecutionId,
            AssignmentId: context.AssignmentId,
            AgentName: agentName,
            Provider: provider,
            RequestedModel: requestedModel,
            ActualModel: actualModel,
            InputTokens: usage?.InputTokenCount,
            OutputTokens: usage?.OutputTokenCount,
            TotalTokens: usage?.TotalTokenCount,
            CachedInputTokens:
                usage?.CachedInputTokenCount,
            ReasoningTokens:
                usage?.ReasoningTokenCount,
            StartedAt: startedAt,
            CompletedAt: GetUtcNow(),
            Duration: duration,
            Status: status,
            ErrorType: errorType,
            IsStreaming: isStreaming,
            RequestedProcessingTier: requestedProcessingTier,
            ActualProcessingTier: actualProcessingTier,
            ProviderRequestId: providerRequestId,
            ProviderCompletionId: providerCompletionId,
            EmployeeIdentity: employeeIdentity ?? agentName,
            MetadataEvidence: CreateMetadataEvidence(
                usage,
                isStreaming,
                usageAmbiguous,
                status),
            PricingRegion: pricingRegion,
            Currency: currency,
            OrganizationIdentity: organizationIdentity);

        Exception? recordingFailure = null;
        var usageRecorded = false;
        try
        {
            recorder.Record(record);
            usageRecorded = true;
        }
        catch (Exception exception)
        {
            recordingFailure = exception;
            _logger.LogError("Usage recording failed. RequestId: {RequestId}, ExecutionId: {ExecutionId}, Agent: {AgentName}, ErrorType: {ErrorType}",
                requestId, record.ExecutionId, record.AgentName, exception.GetType().Name);
        }

        if (usageRecorded && actualCostCalculator is not null && financialRecorder is not null)
        {
            try
            {
                var financialRecord = actualCostCalculator.Calculate(record, GetUtcNow());
                if (!FinancialUsageCostRecordValidator.MatchesUsage(record, financialRecord, out var reason))
                    throw new InvalidOperationException($"Calculated financial result does not match usage: {reason}");
                if (financialRecorder.RecordFinancial(financialRecord) == FinancialRecordDisposition.ConflictingDuplicate)
                    throw new InvalidOperationException("A conflicting financial record already exists for this provider request.");
            }
            catch (Exception exception)
            {
                recordingFailure = exception;
                _logger.LogError("Financial calculation or recording failed. RequestId: {RequestId}, ExecutionId: {ExecutionId}, Agent: {AgentName}, ErrorType: {ErrorType}",
                    requestId, record.ExecutionId, record.AgentName, exception.GetType().Name);
            }
        }

        Exception? finalizationFailure = null;
        if (budgetSettlementService is not null)
        {
            try
            {
                if (!usageRecorded)
                {
                    var unresolved = budgetSettlementService.PreserveUnresolved(requestId, "usage-unavailable");
                    if (unresolved.Disposition == BudgetOperationDisposition.OperationalFailure)
                        throw new BudgetFinalizationException("Unable to preserve unresolved financial exposure.");
                }
                else
                {
                    var result = budgetSettlementService.SettleRecordedUsage(requestId);
                    if (result.Disposition == BudgetSettlementDisposition.OperationalFailure ||
                        (status == UsageExecutionStatus.Completed && result.Disposition == BudgetSettlementDisposition.Rejected))
                        throw new BudgetFinalizationException("Budget settlement could not be finalized.");
                }
            }
            catch (Exception exception)
            {
                finalizationFailure = exception;
                _logger.LogError("Budget finalization failed. RequestId: {RequestId}, ErrorType: {ErrorType}",
                    requestId, exception.GetType().Name);
                try
                {
                    var unresolved = budgetSettlementService.PreserveUnresolved(requestId, "settlement-unavailable");
                    if (unresolved.Disposition == BudgetOperationDisposition.OperationalFailure)
                        _logger.LogError("Unresolved exposure could not be recorded. RequestId: {RequestId}", requestId);
                }
                catch (Exception cleanupException)
                {
                    _logger.LogError("Unresolved exposure preservation failed. RequestId: {RequestId}, ErrorType: {ErrorType}",
                        requestId, cleanupException.GetType().Name);
                }
            }
        }

        if (status is UsageExecutionStatus.Completed or UsageExecutionStatus.Incomplete)
        {
            if (recordingFailure is not null)
                throw new UsageRecordingException(usageRecorded
                    ? "The AI request usage was recorded, but its financial result could not be recorded."
                    : "The AI request completed or ended, but its usage could not be recorded.", recordingFailure);
            if (finalizationFailure is not null)
                throw new BudgetFinalizationException("Budget finalization failed.", finalizationFailure);
        }
    }

    private void ReadProviderResponseMetadata(
        Guid requestId,
        out string? providerRequestId)
    {
        providerRequestId = null;

        try
        {
            if (authorizationContext is IProviderResponseMetadataContext metadataContext &&
                metadataContext.TryGetProviderResponseMetadata(
                    requestId,
                    out var capturedRequestId,
                    out _))
            {
                providerRequestId = capturedRequestId;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(
                "Provider response metadata extraction failed. RequestId: {RequestId}, ErrorType: {ErrorType}",
                requestId,
                exception.GetType().Name);
        }
    }

    private static string? ReadStringProperty(
        AdditionalPropertiesDictionary? properties,
        string key)
    {
        if (properties is not null &&
            properties.TryGetValue(key, out var value) &&
            value is string text &&
            !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        return null;
    }

    private static BillingMetadataEvidence CreateMetadataEvidence(
        UsageDetails? usage,
        bool isStreaming,
        bool usageAmbiguous,
        UsageExecutionStatus executionStatus)
    {
        bool? streamCompletedSuccessfully = isStreaming
            ? executionStatus == UsageExecutionStatus.Completed
            : null;

        if (usageAmbiguous)
        {
            return new BillingMetadataEvidence(
                null,
                null,
                null,
                null,
                null,
                null,
                BillingEvidenceStatus.Ambiguous,
                BillingEvidenceStatus.Unavailable,
                streamCompletedSuccessfully,
                null,
                true,
                BillingEvidenceSource.MicrosoftExtensionsAi);
        }

        if (usage is null)
        {
            return new BillingMetadataEvidence(
                null,
                null,
                null,
                null,
                null,
                null,
                BillingEvidenceStatus.Missing,
                BillingEvidenceStatus.Unavailable,
                streamCompletedSuccessfully,
                null,
                false,
                BillingEvidenceSource.MicrosoftExtensionsAi);
        }

        var input = CreateTokenEvidence(usage.InputTokenCount, null, null);
        var output = CreateTokenEvidence(usage.OutputTokenCount, null, null);
        var total = CreateTokenEvidence(usage.TotalTokenCount, null, null);
        var cached = CreateTokenEvidence(
            usage.CachedInputTokenCount,
            usage.InputTokenCount,
            true);
        var reasoning = CreateTokenEvidence(
            usage.ReasoningTokenCount,
            usage.OutputTokenCount,
            true);

        var status = BillingEvidenceStatus.Available;
        if (HasInvalidEvidence(input, output, total, cached, reasoning))
            status = BillingEvidenceStatus.Invalid;
        if (IsInconsistent(input, cached, reasoning, usage))
            status = BillingEvidenceStatus.Inconsistent;

        return new BillingMetadataEvidence(
            input,
            output,
            total,
            cached,
            new BillingTokenEvidence(
                null,
                BillingEvidenceStatus.Unsupported,
                BillingEvidenceSource.Unavailable),
            reasoning,
            status,
            BillingEvidenceStatus.Unavailable,
            streamCompletedSuccessfully,
            null,
            true,
            BillingEvidenceSource.MicrosoftExtensionsAi);
    }

    private static BillingTokenEvidence CreateTokenEvidence(
        long? value,
        long? parentValue,
        bool? isSubset)
    {
        if (value is null)
        {
            return new BillingTokenEvidence(
                null,
                BillingEvidenceStatus.Missing,
                BillingEvidenceSource.MicrosoftExtensionsAi);
        }

        if (value.Value < 0)
        {
            return new BillingTokenEvidence(
                value,
                BillingEvidenceStatus.Invalid,
                BillingEvidenceSource.MicrosoftExtensionsAi);
        }

        if (isSubset == true &&
            parentValue.HasValue &&
            value.Value > parentValue.Value)
        {
            return new BillingTokenEvidence(
                value,
                BillingEvidenceStatus.Inconsistent,
                BillingEvidenceSource.MicrosoftExtensionsAi);
        }

        return new BillingTokenEvidence(
            value,
            BillingEvidenceStatus.Available,
            BillingEvidenceSource.MicrosoftExtensionsAi);
    }

    private static bool HasInvalidEvidence(
        params BillingTokenEvidence[] evidence)
    {
        return evidence.Any(item =>
            item.Status is BillingEvidenceStatus.Invalid or
                BillingEvidenceStatus.Inconsistent);
    }

    private static bool IsInconsistent(
        BillingTokenEvidence input,
        BillingTokenEvidence cached,
        BillingTokenEvidence reasoning,
        UsageDetails usage)
    {
        if (usage.InputTokenCount.HasValue &&
            usage.OutputTokenCount.HasValue &&
            usage.TotalTokenCount.HasValue)
        {
            try
            {
                var sum = checked(
                    usage.InputTokenCount.Value +
                    usage.OutputTokenCount.Value);

                if (usage.TotalTokenCount.Value != sum)
                    return true;
            }
            catch (OverflowException)
            {
                return true;
            }
        }

        return cached.Status == BillingEvidenceStatus.Inconsistent ||
            reasoning.Status == BillingEvidenceStatus.Inconsistent;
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

    private DateTimeOffset GetUtcNow() =>
        timeProvider?.GetUtcNow() ?? DateTimeOffset.UtcNow;

    private ProviderRequestAuthorization? CreateAuthorization(
        Guid requestId,
        DateTimeOffset requestOccurredAtUtc,
        UsageExecutionContextSnapshot context,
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
            ExecutionId: context.ExecutionId,
            AssignmentId: context.AssignmentId,
            AgentName: agentName,
            Provider: provider,
            Model: defaultModel,
            ProcessingTier: requestedProcessingTier,
            MaximumOutputTokens: maximumOutputTokens,
            IsStreaming: isStreaming,
            IssuedAt: now,
            ExpiresAt: now.Add(
                requestPolicy.MaximumAuthorizationLifetime),
            RequestOccurredAtUtc: requestOccurredAtUtc);

        policyEvaluator.Validate(authorization);

        return authorization;
    }

    private UsageExecutionContextSnapshot GetInvocationCorrelation()
    {
        if (employeeExecutionContext is null)
        {
            return executionContext.GetCurrentSnapshot();
        }

        var bound = employeeExecutionContext.Capture();

        if (!StringComparer.Ordinal.Equals(
                bound.RegisteredAgentKey,
                agentName) ||

            !StringComparer.Ordinal.Equals(
                bound.EmployeeId,
                employeeIdentity) ||

            !StringComparer.Ordinal.Equals(
                bound.OrganizationId,
                organizationIdentity))
        {
            throw new InvalidOperationException(
                "Employee execution identity mismatch.");
        }

        return bound.Scope.Correlation;
    }
}