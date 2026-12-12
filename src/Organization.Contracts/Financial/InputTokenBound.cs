namespace Organization.Contracts.Financial;

public sealed record InputTokenBound(
    InputTokenBoundStatus Status,
    long? MaximumInputTokens,
    string Strategy,
    string? EvidenceReference,
    string? RejectionReason,
    long? EstimatedInputTokens = null)
{
    public bool IsVerified =>
        Status == InputTokenBoundStatus.Verified &&
        MaximumInputTokens is > 0 &&
        EstimatedInputTokens is null &&
        !string.IsNullOrWhiteSpace(Strategy) &&
        !string.IsNullOrWhiteSpace(EvidenceReference) &&
        RejectionReason is null;

    public bool IsEstimated =>
        Status == InputTokenBoundStatus.Estimated &&
        MaximumInputTokens is null &&
        EstimatedInputTokens is > 0 &&
        !string.IsNullOrWhiteSpace(Strategy) &&
        !string.IsNullOrWhiteSpace(EvidenceReference) &&
        RejectionReason is null;
}