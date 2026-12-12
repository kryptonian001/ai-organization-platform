namespace Organization.Contracts.Financial;

public sealed record InputTokenBound(
    InputTokenBoundStatus Status,
    long? MaximumInputTokens,
    string Strategy,
    string? EvidenceReference,
    string? RejectionReason)
{
    public bool IsVerified =>
        Status == InputTokenBoundStatus.Verified &&
        MaximumInputTokens is > 0 &&
        !string.IsNullOrWhiteSpace(Strategy) &&
        !string.IsNullOrWhiteSpace(EvidenceReference);
}