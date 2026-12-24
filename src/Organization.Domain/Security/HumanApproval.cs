namespace Organization.Domain.Security;

public enum HumanApprovalStatus
{
    Pending = 1,
    Approved,
    Rejected,
    Revoked,
    Consumed
}

public sealed record HumanApprovalTarget(
    string Action,
    string OrganizationId,
    Guid ExecutionId,
    string RepositoryId,
    string BaseRevision,
    string CandidateRevision,
    string EvidenceSha256)
{
    public const string ReleaseHandoffAction =
        "ReleaseHandoff";

    public bool IsValid()
    {
        return StringComparer.Ordinal.Equals(
                   Action,
                   ReleaseHandoffAction) &&
               !string.IsNullOrWhiteSpace(
                   OrganizationId) &&
               ExecutionId != Guid.Empty &&
               IsCanonicalResourceId(RepositoryId) &&
               IsCanonicalRevision(BaseRevision) &&
               IsCanonicalRevision(CandidateRevision) &&
               IsLowerHex(EvidenceSha256, 64);
    }

    private static bool IsCanonicalResourceId(
        string? value)
    {
        return value is { Length: > 0 and <= 64 } &&
               value.All(c =>
                   c is >= 'a' and <= 'z' or
                        >= '0' and <= '9' or
                        '-' or '_');
    }

    private static bool IsCanonicalRevision(
        string? value)
    {
        return IsLowerHex(value, 40) ||
               IsLowerHex(value, 64);
    }

    private static bool IsLowerHex(
        string? value,
        int length)
    {
        return value is not null &&
               value.Length == length &&
               value.All(c =>
                   c is >= '0' and <= '9' or
                        >= 'a' and <= 'f');
    }
}

public sealed record HumanApproval(
    Guid ApprovalId,
    Guid ActionId,
    HumanApprovalTarget Target,
    string RequestedBy,
    string? ApprovedBy,
    string PolicyVersion,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset ChangedAtUtc,
    DateTimeOffset? ApprovedAtUtc,
    HumanApprovalStatus Status)
{
    public bool CanTransitionTo(
        HumanApprovalStatus next)
    {
        return Status switch
        {
            HumanApprovalStatus.Pending =>
                next is
                    HumanApprovalStatus.Approved or
                    HumanApprovalStatus.Rejected,

            HumanApprovalStatus.Approved =>
                next is
                    HumanApprovalStatus.Revoked or
                    HumanApprovalStatus.Consumed,

            _ => false
        };
    }

    public bool IsExpired(
        DateTimeOffset now)
    {
        return now >= ExpiresAtUtc;
    }
}