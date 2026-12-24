using Organization.Domain.Security;

namespace AgentEvaluationTests.Security;

public sealed class HumanApprovalDomainTests
{
    private static HumanApprovalTarget Target => new(
        HumanApprovalTarget.ReleaseHandoffAction, "synthetic-organization", Guid.Parse("d0482017-c7c5-4926-b903-18e241982510"),
        "repo_1-test", new string('a', 40), new string('b', 64), new string('c', 64));

    [Theory]
    [InlineData("action-null")]
    [InlineData("action-empty")]
    [InlineData("action-case")]
    [InlineData("action-deploy")]
    [InlineData("organization-null")]
    [InlineData("organization-empty")]
    [InlineData("organization-whitespace")]
    [InlineData("execution-empty")]
    [InlineData("repository-null")]
    [InlineData("repository-empty")]
    [InlineData("repository-long")]
    [InlineData("repository-uppercase")]
    [InlineData("repository-slash")]
    [InlineData("base-null")]
    [InlineData("base-empty")]
    [InlineData("base-short")]
    [InlineData("base-uppercase")]
    [InlineData("base-nonhex")]
    [InlineData("candidate-null")]
    [InlineData("candidate-empty")]
    [InlineData("candidate-long")]
    [InlineData("candidate-uppercase")]
    [InlineData("candidate-nonhex")]
    [InlineData("digest-null")]
    [InlineData("digest-empty")]
    [InlineData("digest-short")]
    [InlineData("digest-long")]
    [InlineData("digest-uppercase")]
    [InlineData("digest-nonhex")]
    public void InvalidTargetComponentsAreRejected(string variant)
    {
        var target = Target;
        target = variant switch
        {
            "action-null" => target with { Action = null! },
            "action-empty" => target with { Action = "" },
            "action-case" => target with { Action = "releasehandoff" },
            "action-deploy" => target with { Action = "ProductionDeployment" },
            "organization-null" => target with { OrganizationId = null! },
            "organization-empty" => target with { OrganizationId = "" },
            "organization-whitespace" => target with { OrganizationId = "  " },
            "execution-empty" => target with { ExecutionId = Guid.Empty },
            "repository-null" => target with { RepositoryId = null! },
            "repository-empty" => target with { RepositoryId = "" },
            "repository-long" => target with { RepositoryId = new string('a', 65) },
            "repository-uppercase" => target with { RepositoryId = "Repo" },
            "repository-slash" => target with { RepositoryId = "a/b" },
            "base-null" => target with { BaseRevision = null! },
            "base-empty" => target with { BaseRevision = "" },
            "base-short" => target with { BaseRevision = new string('a', 39) },
            "base-uppercase" => target with { BaseRevision = new string('A', 40) },
            "base-nonhex" => target with { BaseRevision = new string('g', 40) },
            "candidate-null" => target with { CandidateRevision = null! },
            "candidate-empty" => target with { CandidateRevision = "" },
            "candidate-long" => target with { CandidateRevision = new string('a', 65) },
            "candidate-uppercase" => target with { CandidateRevision = new string('B', 64) },
            "candidate-nonhex" => target with { CandidateRevision = new string('g', 64) },
            "digest-null" => target with { EvidenceSha256 = null! },
            "digest-empty" => target with { EvidenceSha256 = "" },
            "digest-short" => target with { EvidenceSha256 = new string('c', 63) },
            "digest-long" => target with { EvidenceSha256 = new string('c', 65) },
            "digest-uppercase" => target with { EvidenceSha256 = new string('C', 64) },
            "digest-nonhex" => target with { EvidenceSha256 = new string('z', 64) },
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        Assert.False(target.IsValid());
    }

    [Theory]
    [InlineData(40, 40, 1)]
    [InlineData(40, 64, 64)]
    [InlineData(64, 40, 1)]
    [InlineData(64, 64, 64)]
    public void CanonicalBoundariesAreAccepted(int baseLength, int candidateLength, int repositoryLength)
    {
        Assert.True((Target with { BaseRevision = new string('a', baseLength), CandidateRevision = new string('b', candidateLength), RepositoryId = new string('a', repositoryLength) }).IsValid());
    }

    public static TheoryData<HumanApprovalStatus, HumanApprovalStatus, bool> Transitions
    {
        get
        {
            var data = new TheoryData<HumanApprovalStatus, HumanApprovalStatus, bool>();
            HumanApprovalStatus[] statuses = [(HumanApprovalStatus)0, HumanApprovalStatus.Pending, HumanApprovalStatus.Approved, HumanApprovalStatus.Rejected, HumanApprovalStatus.Revoked, HumanApprovalStatus.Consumed, (HumanApprovalStatus)999];
            foreach (var current in statuses)
            foreach (var next in statuses)
                data.Add(current, next, (current == HumanApprovalStatus.Pending && next is HumanApprovalStatus.Approved or HumanApprovalStatus.Rejected) || (current == HumanApprovalStatus.Approved && next is HumanApprovalStatus.Revoked or HumanApprovalStatus.Consumed));
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Transitions))]
    public void TransitionMatrixIsClosed(HumanApprovalStatus current, HumanApprovalStatus next, bool allowed)
    {
        Assert.Equal(allowed, Approval(current).CanTransitionTo(next));
    }

    [Fact]
    public void ExpirationIsInclusiveAndTargetHasValueEquality()
    {
        var approval = Approval(HumanApprovalStatus.Pending);
        Assert.False(approval.IsExpired(approval.ExpiresAtUtc.AddTicks(-1)));
        Assert.True(approval.IsExpired(approval.ExpiresAtUtc));
        Assert.True(approval.IsExpired(approval.ExpiresAtUtc.AddTicks(1)));
        Assert.Equal(Target, Target with { });
        Assert.NotEqual(Target, Target with { CandidateRevision = new string('d', 64) });
        var changed = approval with { Target = Target with { EvidenceSha256 = new string('d', 64) } };
        Assert.Equal(Target, approval.Target);
        Assert.NotEqual(approval.Target, changed.Target);
    }

    private static HumanApproval Approval(HumanApprovalStatus status)
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new(Guid.NewGuid(), Guid.NewGuid(), Target, "owner", null, "policy", now, now.AddMinutes(15), now, null, status);
    }
}
