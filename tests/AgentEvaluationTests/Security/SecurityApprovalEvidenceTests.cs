using AgentEvaluationTests.Infrastructure;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Organization.Infrastructure.Security;

namespace AgentEvaluationTests.Security;

public sealed class SecurityApprovalEvidenceTests
{
    private static readonly DateTimeOffset Initial = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AUDIT_001_PendingApprovalPreservesTrustedIdentityAndEvidenceDigest()
    {
        var fixture = new RealApprovalFixture();
        var approval = fixture.Create();
        var entry = Assert.Single(fixture.Journal.GetEntries());
        Assert.Equal(approval.ApprovalId, entry.InvocationId);
        Assert.Equal(approval.ApprovalId, entry.Approval!.ApprovalId);
        Assert.Equal(approval.ActionId, entry.Approval.ActionId);
        Assert.Equal(fixture.Target.OrganizationId, entry.Approval.Target.OrganizationId);
        Assert.Equal(fixture.Target.RepositoryId, entry.Approval.Target.RepositoryId);
        Assert.Equal(fixture.Target.BaseRevision, entry.Approval.Target.BaseRevision);
        Assert.Equal(fixture.Target.CandidateRevision, entry.Approval.Target.CandidateRevision);
        Assert.Equal(fixture.Target.EvidenceSha256, entry.Approval.Target.EvidenceSha256);
        Assert.Equal(ApprovalFixture.Owner, entry.Approval.RequestedBy);
        Assert.Equal(HumanApprovalStatus.Pending, entry.Approval.Status);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(fixture.Journal.GetEvidence()));
    }

    [Fact]
    public void AUDIT_002_ApprovedAndConsumedTransitionsPreserveCorrelationAndStatusSnapshots()
    {
        var fixture = new RealApprovalFixture();
        var approval = fixture.Create();
        var approved = fixture.Authority.Advance(approval.ApprovalId, approval.Target, HumanApprovalStatus.Approved, ApprovalFixture.Owner, TestContext.Current.CancellationToken);
        var consumed = fixture.Authority.Advance(approval.ApprovalId, approval.Target, HumanApprovalStatus.Consumed, ApprovalFixture.Owner, TestContext.Current.CancellationToken);
        var entries = fixture.Journal.GetEntries();
        Assert.Equal(3, entries.Count);
        Assert.All(entries, entry => Assert.Equal(approval.ApprovalId, entry.InvocationId));
        Assert.All(entries, entry => Assert.Equal(approval.ActionId, entry.Approval!.ActionId));
        Assert.Equal(HumanApprovalStatus.Pending, entries[0].Approval!.Status);
        Assert.Equal(HumanApprovalStatus.Approved, entries[1].Approval!.Status);
        Assert.Equal(ApprovalFixture.Owner, entries[1].Approval!.ApprovedBy);
        Assert.Equal(HumanApprovalStatus.Consumed, entries[2].Approval!.Status);
        Assert.Equal(approval.ApprovalId, approved.ApprovalId);
        Assert.Equal(approval.ApprovalId, consumed.ApprovalId);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(fixture.Journal.GetEvidence()));
    }

    [Fact]
    public void AUDIT_003_DeniedMismatchRetainsStoredApprovalSnapshotNotReplacement()
    {
        var fixture = new RealApprovalFixture();
        var approval = fixture.Create();
        var attackerSupplied = approval.Target with { CandidateRevision = new string('d', 40) };
        var ex = Assert.Throws<InvalidOperationException>(() => fixture.Authority.Advance(approval.ApprovalId, attackerSupplied, HumanApprovalStatus.Approved, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        Assert.Equal("ApprovalBindingMismatch", ex.Message);
        var denial = fixture.Journal.GetEntries()[^1].Approval;
        Assert.NotNull(denial);
        Assert.Equal(approval.ApprovalId, denial.ApprovalId);
        Assert.Equal(approval.ActionId, denial.ActionId);
        Assert.Equal(approval.Target, denial.Target);
        Assert.Equal(HumanApprovalStatus.Pending, denial.Status);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(fixture.Journal.GetEvidence()));
    }

    [Fact]
    public void AUDIT_004_UnknownOrInvalidApprovalTargetCreatesNoTrustedSnapshot()
    {
        var unknown = new RealApprovalFixture();
        Assert.Throws<InvalidOperationException>(() => unknown.Authority.Advance(Guid.NewGuid(), unknown.Target, HumanApprovalStatus.Approved, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        var unknownEntry = Assert.Single(unknown.Journal.GetEntries());
        Assert.Null(unknownEntry.Approval);

        var invalid = new RealApprovalFixture();
        Assert.Throws<InvalidOperationException>(() => invalid.Authority.Create(invalid.Target with { Action = "Deploy" }, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        var invalidEntry = Assert.Single(invalid.Journal.GetEntries());
        Assert.Null(invalidEntry.Approval);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(unknown.Journal.GetEvidence()));
        Assert.True(ToolAuditEvidenceIntegrity.Verify(invalid.Journal.GetEvidence()));
    }

    private sealed class RealApprovalFixture
    {
        internal readonly InMemoryToolAuditJournal Journal = new();
        internal readonly HumanApprovalAuthority Authority;
        internal readonly HumanApprovalTarget Target;

        internal RealApprovalFixture()
        {
            var source = new SyntheticEmployeeDirectoryStore().Load();
            var directory = new EmployeeDirectory(source.OrganizationId, source.Employees.Select(employee =>
                new Employee(employee.Id, employee.Role, true, employee.ConfiguredCapabilities)));
            var scope = new PilotResourceScope(source.OrganizationId, "site", "synthetic-repo", new string('a', 40), "engineering", "qa");
            var executionId = Guid.NewGuid();
            var clock = new ManualTimeProvider(Initial);
            var lifecycle = new InMemoryExecutionLifecycleStore(clock);
            lifecycle.Start(executionId, AdvisoryExecutionPurpose.Delegation,
                new WorkItemSeed(source.OrganizationId, "Synthetic approval") { ResourceScope = scope },
                new AdvisoryExecutionOrigin(ApprovalFixture.Owner, AdvisoryExecutionPurpose.Delegation));
            var engineer = directory.RequireActive("SoftwareEngineer");
            var qa = directory.RequireActive("QAEngineer");
            var engineerAssignment = new WorkAssignment(Guid.NewGuid(), 1, directory.RequireActive("CTO").Id, engineer.Id, "SoftwareEngineer", "Synthetic", "Synthetic", ["criterion"], [], WorkAssignmentStatus.Planned);
            var qaAssignment = new WorkAssignment(Guid.NewGuid(), 2, directory.RequireActive("CTO").Id, qa.Id, "QAEngineer", "Synthetic", "Synthetic", ["criterion"], [], WorkAssignmentStatus.Planned);
            lifecycle.RecordPlan(executionId, [engineerAssignment, qaAssignment]);
            foreach (var assignment in new[] { engineerAssignment, qaAssignment })
            {
                lifecycle.StartAssignment(executionId, assignment.AssignmentId);
                lifecycle.FinishAssignment(executionId, assignment.AssignmentId, WorkAssignmentStatus.Completed);
            }
            lifecycle.Transition(executionId, ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted);
            Target = new HumanApprovalTarget(HumanApprovalTarget.ReleaseHandoffAction, source.OrganizationId, executionId,
                scope.RepositoryId, scope.RepositoryRevision, new string('b', 40), new string('c', 64));
            Authority = new HumanApprovalAuthority(directory, lifecycle, new ApprovedPilotResources(scope), Journal, clock, ApprovalFixture.Owner);
        }

        internal HumanApproval Create() => Authority.Create(Target, ApprovalFixture.Owner, TestContext.Current.CancellationToken);

        private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => utcNow;
        }
    }
}
