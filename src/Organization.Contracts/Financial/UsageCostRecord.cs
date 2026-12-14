using System.Collections.ObjectModel;
using Organization.Contracts.Usage;

namespace Organization.Contracts.Financial;

public enum UsageCostReconciliationStatus
{
    NotReconciled = 1,
    Pending = 2,
    Reconciled = 3
}

public sealed record UsageCostRecord(
    Guid RequestId,
    Guid? ExecutionId,
    Guid? AssignmentId,
    string AgentName,
    string Provider,
    string? Model,
    Guid? PricingId,
    string? Currency,
    decimal? InputCost,
    decimal? CachedInputCost,
    decimal? OutputCost,
    decimal? TotalCost,
    UsageCostStatus Status,
    string? Reason,
    DateTimeOffset CalculatedAt,
    string? RequestedProcessingTier = null,
    string? ActualProcessingTier = null,
    string? PricingProcessingTier = null,
    string? RequestedModel = null,
    string? OrganizationIdentity = null,
    string? EmployeeIdentity = null,
    string? PricingRegion = null,
    string? BillingProfile = null,
    string? ProviderRequestId = null,
    string? ProviderCompletionId = null,
    DateTimeOffset RequestOccurredAt = default,
    decimal? CacheWriteCost = null,
    BillingMetadataEvidence? BillingEvidence = null,
    UsageCostReconciliationStatus ReconciliationStatus = UsageCostReconciliationStatus.NotReconciled)
{
    private IReadOnlyDictionary<string, BillingTokenEvidence> _cacheWriteRetentionTokens =
        new ReadOnlyDictionary<string, BillingTokenEvidence>(
            new Dictionary<string, BillingTokenEvidence>(StringComparer.Ordinal));

    public IReadOnlyDictionary<string, BillingTokenEvidence> CacheWriteRetentionTokens
    {
        get => _cacheWriteRetentionTokens;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _cacheWriteRetentionTokens = new ReadOnlyDictionary<string, BillingTokenEvidence>(
                new Dictionary<string, BillingTokenEvidence>(value, StringComparer.Ordinal));
        }
    }

    public UsageCostEstimationMetadata? EstimationMetadata { get; init; }

    public bool IsFinanciallyEquivalentTo(UsageCostRecord? other)
    {
        if (other is null ||
            RequestId != other.RequestId ||
            ExecutionId != other.ExecutionId ||
            AssignmentId != other.AssignmentId ||
            AgentName != other.AgentName ||
            Provider != other.Provider ||
            Model != other.Model ||
            PricingId != other.PricingId ||
            Currency != other.Currency ||
            InputCost != other.InputCost ||
            CachedInputCost != other.CachedInputCost ||
            OutputCost != other.OutputCost ||
            TotalCost != other.TotalCost ||
            Status != other.Status ||
            Reason != other.Reason ||
            RequestedProcessingTier != other.RequestedProcessingTier ||
            ActualProcessingTier != other.ActualProcessingTier ||
            PricingProcessingTier != other.PricingProcessingTier ||
            RequestedModel != other.RequestedModel ||
            OrganizationIdentity != other.OrganizationIdentity ||
            EmployeeIdentity != other.EmployeeIdentity ||
            PricingRegion != other.PricingRegion ||
            BillingProfile != other.BillingProfile ||
            ProviderRequestId != other.ProviderRequestId ||
            ProviderCompletionId != other.ProviderCompletionId ||
            RequestOccurredAt != other.RequestOccurredAt ||
            CacheWriteCost != other.CacheWriteCost ||
            BillingEvidence != other.BillingEvidence ||
            EstimationMetadata != other.EstimationMetadata ||
            ReconciliationStatus != other.ReconciliationStatus ||
            CacheWriteRetentionTokens.Count != other.CacheWriteRetentionTokens.Count)
        {
            return false;
        }

        return CacheWriteRetentionTokens.All(pair =>
            other.CacheWriteRetentionTokens.TryGetValue(pair.Key, out var value) &&
            pair.Value == value);
    }
}
