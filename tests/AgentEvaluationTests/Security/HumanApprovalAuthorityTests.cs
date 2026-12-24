using AgentEvaluationTests.Infrastructure;
using Moq;
using Organization.Application.Interfaces.Runtime;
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

namespace AgentEvaluationTests.Security;

public sealed class HumanApprovalAuthorityTests
{
    [Fact]
    public void CreationProducesDistinctServerIdentitiesAndCorrelatedPendingEvidence()
    {
        var f = new ApprovalFixture();
        var first = f.Create();
        var second = f.Create(f.Target with { CandidateRevision = new string('d', 40) });
        Assert.Equal(HumanApprovalStatus.Pending, first.Status);
        Assert.Equal(f.Target, first.Target);
        Assert.Equal(ApprovalFixture.Owner, first.RequestedBy);
        Assert.Null(first.ApprovedBy);
        Assert.NotEqual(Guid.Empty, first.ApprovalId);
        Assert.NotEqual(Guid.Empty, first.ActionId);
        Assert.NotEqual(first.ApprovalId, first.ActionId);
        Assert.NotEqual(first.ApprovalId, second.ApprovalId);
        Assert.NotEqual(first.ActionId, second.ActionId);
        Assert.Equal(first.CreatedAtUtc.Add(HumanApprovalAuthority.ApprovalLifetime), first.ExpiresAtUtc);
        var entry = f.Journal.Entries[0];
        Assert.Equal(first.ApprovalId, entry.InvocationId);
        Assert.Equal(first.Target.ExecutionId, entry.ExecutionId);
        Assert.Equal(first.Target.OrganizationId, entry.OrganizationId);
        Assert.Equal(first.Target.RepositoryId, entry.ResourceId);
        Assert.Equal(HumanApprovalAuthority.PolicyVersion, entry.PolicyVersion);
        Assert.Equal("ApprovalPending", entry.Reason);
        Assert.Equal(ToolAuditOutcome.Completed, entry.Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("other")]
    [InlineData("OWNER")]
    public void OnlyExactOwnerMayCreateOrAdvance(string? actor)
    {
        var f = new ApprovalFixture();
        f.Denied("ApprovalOwnerRequired", () => f.Authority.Create(f.Target, actor!, TestContext.Current.CancellationToken));
        var approval = f.Create();
        f.Denied("ApprovalOwnerRequired", () => f.Advance(approval, HumanApprovalStatus.Approved, actor: actor!));
        Assert.Equal(HumanApprovalStatus.Approved, f.Advance(approval, HumanApprovalStatus.Approved).Status);
        f.Denied("ApprovalOwnerRequired", () => f.Advance(approval, HumanApprovalStatus.Consumed, actor: actor!));
        Assert.Equal(HumanApprovalStatus.Consumed, f.Advance(approval, HumanApprovalStatus.Consumed).Status);
        Assert.Single(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
    }

    [Fact]
    public void MissingOwnerConfigurationAndInvalidTargetsAreDenied()
    {
        var f = new ApprovalFixture(owner: " ");
        f.Denied("ApprovalOwnerRequired", () => f.Authority.Create(f.Target, " ", TestContext.Current.CancellationToken));
        var valid = new ApprovalFixture();
        valid.Denied("InvalidApprovalTarget", () => valid.Authority.Create(null, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        valid.Denied("InvalidApprovalTarget", () => valid.Create(valid.Target with { Action = "Deploy" }));
        Assert.Equal(HumanApprovalStatus.Pending, valid.Create().Status);
    }

    [Theory]
    [InlineData("no-scope", "ApprovalResourceAuthorityUnavailable")]
    [InlineData("unknown", "ApprovalWorkNotEligible")]
    [InlineData("running", "ApprovalWorkNotEligible")]
    [InlineData("failed", "ApprovalWorkNotEligible")]
    [InlineData("cancelled", "ApprovalWorkNotEligible")]
    [InlineData("origin", "ApprovalWorkNotEligible")]
    [InlineData("purpose", "ApprovalWorkNotEligible")]
    [InlineData("organization", "ApprovalOrganizationMismatch")]
    [InlineData("repository", "ApprovalResourceScopeMismatch")]
    [InlineData("revision", "ApprovalResourceScopeMismatch")]
    [InlineData("incomplete", "ApprovalAssignmentsIncomplete")]
    [InlineData("no-engineer", "ApprovalRequiredRolesMissing")]
    [InlineData("no-qa", "ApprovalRequiredRolesMissing")]
    [InlineData("wrong-engineer", "ApprovalRoleBindingMismatch")]
    [InlineData("wrong-qa", "ApprovalRoleBindingMismatch")]
    [InlineData("qa-first", "ApprovalRoleBindingMismatch")]
    [InlineData("qa-before-final-engineering", "ApprovalRoleBindingMismatch")]
    [InlineData("inactive-engineer", "ApprovalPolicyUnavailable")]
    [InlineData("inactive-qa", "ApprovalPolicyUnavailable")]
    [InlineData("store-failure", "ApprovalPolicyUnavailable")]
    public void CurrentAuthorityIsRequired(string variant, string reason)
    {
        var f = new ApprovalFixture(variant);
        var target = variant switch
        {
            "unknown" => f.Target with { ExecutionId = Guid.NewGuid() },
            "organization" => f.Target with { OrganizationId = "other-organization" },
            "repository" => f.Target with { RepositoryId = "other-repo" },
            "revision" => f.Target with { BaseRevision = new string('d', 40) },
            _ => f.Target
        };
        f.Denied(reason, () => f.Create(target));
        Assert.DoesNotContain(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
    }

    [Fact]
    public void IntermediateQaIsPermittedWhenFinalQaFollowsFinalEngineering()
    {
        var f = new ApprovalFixture("intermediate-qa");
        var work = Assert.IsType<WorkItemSnapshot>(f.Current);
        Assert.Equal(ExecutionLifecycleStatus.Completed, work.Execution.State.Status);
        Assert.Equal(new[] { "SoftwareEngineer", "QAEngineer", "SoftwareEngineer", "QAEngineer" },
            work.Work.Assignments.Select(assignment => assignment.AgentKey));
        Assert.Equal(new[] { 1, 2, 3, 4 }, work.Work.Assignments.Select(assignment => assignment.Sequence));
        Assert.All(work.Work.Assignments, assignment => Assert.Equal(WorkAssignmentStatus.Completed, assignment.Status));

        var approval = f.Create();
        Assert.Equal(HumanApprovalStatus.Pending, approval.Status);
        Assert.Equal(HumanApprovalStatus.Approved, f.Advance(approval, HumanApprovalStatus.Approved).Status);
        Assert.Equal(HumanApprovalStatus.Consumed, f.Advance(approval, HumanApprovalStatus.Consumed).Status);
        var handoff = Assert.Single(f.Journal.Entries, entry => entry.Outcome == ToolAuditOutcome.Authorized);
        Assert.Equal("ApprovalConsumed", handoff.Reason);
        Assert.Equal(approval.ApprovalId, handoff.InvocationId);
        Assert.Equal(f.Target.ExecutionId, handoff.ExecutionId);
        f.Denied("ApprovalTransitionDenied", () => f.Advance(approval, HumanApprovalStatus.Consumed));
        Assert.Single(f.Journal.Entries, entry => entry.Outcome == ToolAuditOutcome.Authorized);
    }

    [Theory]
    [InlineData("action")]
    [InlineData("organization")]
    [InlineData("execution")]
    [InlineData("repository")]
    [InlineData("base")]
    [InlineData("candidate")]
    [InlineData("evidence")]
    [InlineData("null")]
    public void EveryTargetFieldIsBoundBeforeTransition(string variant)
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        HumanApprovalTarget? changed = variant switch
        {
            "action" => f.Target with { Action = "Deploy" },
            "organization" => f.Target with { OrganizationId = "other" },
            "execution" => f.Target with { ExecutionId = Guid.NewGuid() },
            "repository" => f.Target with { RepositoryId = "other" },
            "base" => f.Target with { BaseRevision = new string('d', 40) },
            "candidate" => f.Target with { CandidateRevision = new string('d', 40) },
            "evidence" => f.Target with { EvidenceSha256 = new string('d', 64) },
            "null" => null,
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        f.Denied("ApprovalBindingMismatch", () => f.Authority.Advance(approval.ApprovalId, changed, HumanApprovalStatus.Approved, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        Assert.Equal(approval.ApprovalId, f.Journal.Entries[^1].InvocationId);
        Assert.Equal(HumanApprovalStatus.Approved, f.Advance(approval, HumanApprovalStatus.Approved).Status);
        f.Denied("ApprovalBindingMismatch", () => f.Authority.Advance(approval.ApprovalId, changed, HumanApprovalStatus.Consumed, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
        Assert.Equal(HumanApprovalStatus.Consumed, f.Advance(approval, HumanApprovalStatus.Consumed).Status);
    }

    [Theory]
    [InlineData(HumanApprovalStatus.Rejected)]
    [InlineData(HumanApprovalStatus.Revoked)]
    [InlineData(HumanApprovalStatus.Consumed)]
    public void TerminalTransitionsPreventReplay(HumanApprovalStatus final)
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        f.Denied("ApprovalTransitionDenied", () => f.Advance(approval, HumanApprovalStatus.Consumed));
        if (final != HumanApprovalStatus.Rejected) f.Advance(approval, HumanApprovalStatus.Approved);
        Assert.Equal(final, f.Advance(approval, final).Status);
        f.Denied("ApprovalTransitionDenied", () => f.Advance(approval, HumanApprovalStatus.Consumed));
        f.Denied("ApprovalAlreadyExists", () => f.Create());
        Assert.Equal(final == HumanApprovalStatus.Consumed ? 1 : 0, f.Journal.Entries.Count(e => e.Outcome == ToolAuditOutcome.Authorized));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExpirationIsInclusiveAndClockRollbackCannotRestoreAuthority(bool approveFirst)
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        f.Clock.Now = approval.ExpiresAtUtc.AddTicks(-1);
        if (approveFirst)
        {
            var approved = f.Advance(approval, HumanApprovalStatus.Approved);
            Assert.Equal(approval.ExpiresAtUtc, approved.ExpiresAtUtc);
        }
        f.Clock.Now = approval.ExpiresAtUtc;
        var next = approveFirst ? HumanApprovalStatus.Consumed : HumanApprovalStatus.Approved;
        f.Denied("ApprovalExpired", () => f.Advance(approval, next));
        f.Clock.Now = approval.CreatedAtUtc;
        f.Denied("ApprovalExpired", () => f.Advance(approval, next));
        Assert.DoesNotContain(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
    }

    [Theory]
    [InlineData(false, "missing", "ApprovalWorkNotEligible")]
    [InlineData(true, "missing", "ApprovalWorkNotEligible")]
    [InlineData(false, "origin", "ApprovalWorkNotEligible")]
    [InlineData(true, "origin", "ApprovalWorkNotEligible")]
    [InlineData(false, "purpose", "ApprovalWorkNotEligible")]
    [InlineData(true, "purpose", "ApprovalWorkNotEligible")]
    [InlineData(false, "organization", "ApprovalOrganizationMismatch")]
    [InlineData(true, "organization", "ApprovalOrganizationMismatch")]
    [InlineData(false, "scope", "ApprovalResourceScopeMismatch")]
    [InlineData(true, "scope", "ApprovalResourceScopeMismatch")]
    [InlineData(false, "plan", "ApprovalAssignmentsIncomplete")]
    [InlineData(true, "plan", "ApprovalAssignmentsIncomplete")]
    [InlineData(false, "role", "ApprovalRequiredRolesMissing")]
    [InlineData(true, "role", "ApprovalRequiredRolesMissing")]
    [InlineData(false, "binding", "ApprovalRoleBindingMismatch")]
    [InlineData(true, "binding", "ApprovalRoleBindingMismatch")]
    public void AuthorityIsRevalidatedBeforeApprovalAndConsumption(bool consume, string variant, string reason)
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        if (consume) f.Advance(approval, HumanApprovalStatus.Approved);
        var snapshot = f.Current!;
        var changedWork = variant switch
        {
            "organization" => WorkItem.Create(f.Target.ExecutionId, "other", "synthetic"),
            "scope" => WorkItem.Create(f.Target.ExecutionId, f.Target.OrganizationId, "synthetic"),
            "plan" => WorkItem.Create(f.Target.ExecutionId, f.Target.OrganizationId, "synthetic", snapshot.Work.ResourceScope),
            "role" or "binding" => RebuildWork(snapshot.Work, variant),
            _ => snapshot.Work
        };
        f.Current = variant == "missing" ? null : snapshot with
        {
            Work = changedWork,
            Execution = snapshot.Execution with
            {
                InitiatingPrincipal = variant == "origin" ? "other" : snapshot.Execution.InitiatingPrincipal,
                Purpose = variant == "purpose" ? AdvisoryExecutionPurpose.IncidentInvestigation : snapshot.Execution.Purpose
            }
        };
        var next = consume ? HumanApprovalStatus.Consumed : HumanApprovalStatus.Approved;
        f.Denied(reason, () => f.Advance(approval, next));
        Assert.DoesNotContain(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
        f.Current = snapshot;
        Assert.Equal(next, f.Advance(approval, next).Status);
    }

    [Theory]
    [InlineData(HumanApprovalStatus.Rejected)]
    [InlineData(HumanApprovalStatus.Revoked)]
    public void UnauthorizedTerminalActionsLeaveStateUnchanged(HumanApprovalStatus next)
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        if (next == HumanApprovalStatus.Revoked) f.Advance(approval, HumanApprovalStatus.Approved);
        f.Denied("ApprovalOwnerRequired", () => f.Advance(approval, next, "other"));
        Assert.Equal(next, f.Advance(approval, next).Status);
        Assert.DoesNotContain(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
    }

    [Fact]
    public void SuccessfulAuditRecordsAreOrderedAndCorrelated()
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        f.Advance(approval, HumanApprovalStatus.Approved);
        f.Advance(approval, HumanApprovalStatus.Consumed);
        Assert.Equal(new[] { "ApprovalPending", "ApprovalApproved", "ApprovalConsumed" }, f.Journal.Entries.Select(e => e.Reason));
        Assert.Equal(new[] { ToolAuditOutcome.Completed, ToolAuditOutcome.Completed, ToolAuditOutcome.Authorized }, f.Journal.Entries.Select(e => e.Outcome));
        Assert.All(f.Journal.Entries, e =>
        {
            Assert.Equal(approval.ApprovalId, e.InvocationId);
            Assert.Equal(approval.Target.ExecutionId, e.ExecutionId);
            Assert.Equal(approval.Target.RepositoryId, e.ResourceId);
        });
    }

    [Fact]
    public void UnknownIdsAndPrecancellationCannotChangeState()
    {
        var f = new ApprovalFixture();
        f.Denied("ApprovalUnknown", () => f.Authority.Advance(Guid.NewGuid(), f.Target, HumanApprovalStatus.Approved, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => f.Authority.Create(f.Target, ApprovalFixture.Owner, cts.Token));
        var approval = f.Create();
        Assert.ThrowsAny<OperationCanceledException>(() => f.Authority.Advance(approval.ApprovalId, f.Target, HumanApprovalStatus.Approved, ApprovalFixture.Owner, cts.Token));
        f.Advance(approval, HumanApprovalStatus.Approved);
        Assert.ThrowsAny<OperationCanceledException>(() => f.Authority.Advance(approval.ApprovalId, f.Target, HumanApprovalStatus.Consumed, ApprovalFixture.Owner, cts.Token));
        Assert.Equal(HumanApprovalStatus.Consumed, f.Advance(approval, HumanApprovalStatus.Consumed).Status);
        Assert.Single(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
    }

    [Theory]
    [InlineData(HumanApprovalStatus.Rejected)]
    [InlineData(HumanApprovalStatus.Revoked)]
    public void PrecancellationAlsoPreventsRejectionAndRevocation(HumanApprovalStatus next)
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        if (next == HumanApprovalStatus.Revoked) f.Advance(approval, HumanApprovalStatus.Approved);
        var count = f.Journal.Entries.Count;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => f.Authority.Advance(approval.ApprovalId, approval.Target, next, ApprovalFixture.Owner, cts.Token));
        Assert.Equal(count, f.Journal.Entries.Count);
        Assert.Equal(next, f.Advance(approval, next).Status);
    }

    [Fact]
    public void DenialAuditFailureDoesNotMutateApproval()
    {
        var f = new ApprovalFixture();
        var approval = f.Create();
        f.Journal.FailReason = "ApprovalBindingMismatch";
        Assert.Throws<AuditFailureException>(() => f.Authority.Advance(approval.ApprovalId, approval.Target with { EvidenceSha256 = new string('d', 64) }, HumanApprovalStatus.Approved, ApprovalFixture.Owner, TestContext.Current.CancellationToken));
        f.Journal.FailReason = null;
        Assert.Equal(HumanApprovalStatus.Approved, f.Advance(approval, HumanApprovalStatus.Approved).Status);
        Assert.DoesNotContain(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
    }

    [Theory]
    [InlineData("ApprovalPending")]
    [InlineData("ApprovalApproved")]
    [InlineData("ApprovalRejected")]
    [InlineData("ApprovalRevoked")]
    [InlineData("ApprovalConsumed")]
    public void AuditFailurePreventsStateMutation(string failure)
    {
        var f = new ApprovalFixture();
        if (failure == "ApprovalPending")
        {
            f.Journal.FailReason = failure;
            Assert.Throws<AuditFailureException>(() => f.Create());
            f.Journal.FailReason = null;
            Assert.Equal(HumanApprovalStatus.Pending, f.Create().Status);
            return;
        }
        var approval = f.Create();
        var next = failure switch
        {
            "ApprovalApproved" => HumanApprovalStatus.Approved,
            "ApprovalRejected" => HumanApprovalStatus.Rejected,
            "ApprovalRevoked" => HumanApprovalStatus.Revoked,
            _ => HumanApprovalStatus.Consumed
        };
        if (next is HumanApprovalStatus.Revoked or HumanApprovalStatus.Consumed) f.Advance(approval, HumanApprovalStatus.Approved);
        f.Journal.FailReason = failure;
        Assert.Throws<AuditFailureException>(() => f.Advance(approval, next));
        Assert.DoesNotContain(f.Journal.Entries, e => e.Outcome == ToolAuditOutcome.Authorized);
        f.Journal.FailReason = null;
        Assert.Equal(next, f.Advance(approval, next).Status);
        Assert.Equal(failure, f.Journal.Entries[^1].Reason);
        Assert.Equal(approval.ApprovalId, f.Journal.Entries[^1].InvocationId);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("consume")]
    [InlineData("revoke-consume")]
    public async Task ConcurrentOperationsHaveAtMostOneWinner(string operation)
    {
        var f = new ApprovalFixture();
        HumanApproval? approval = null;
        if (operation != "create")
        {
            approval = f.Create();
            f.Advance(approval, HumanApprovalStatus.Approved);
        }
        using var barrier = new Barrier(2);
        var ct = TestContext.Current.CancellationToken;
        Task<string> Start(int index) => Task.Run(() =>
        {
            barrier.SignalAndWait(ct);
            try
            {
                if (operation == "create") f.Create();
                else f.Advance(approval!, operation == "revoke-consume" && index == 0 ? HumanApprovalStatus.Revoked : HumanApprovalStatus.Consumed);
                return "success";
            }
            catch (InvalidOperationException ex) { return ex.Message; }
        }, ct);
        var results = await Task.WhenAll(Start(0), Start(1));
        Assert.Single(results, r => r == "success");
        Assert.Single(results, r => r == (operation == "create" ? "ApprovalAlreadyExists" : "ApprovalTransitionDenied"));
        var expectedHandoffs = operation == "consume" || (operation == "revoke-consume" && results[1] == "success") ? 1 : 0;
        Assert.Equal(expectedHandoffs, f.Journal.Entries.Count(e => e.Outcome == ToolAuditOutcome.Authorized));
    }

    private static WorkItem RebuildWork(WorkItem original, string variant)
    {
        var assignments = original.Assignments
            .Where(a => variant != "role" || a.AgentKey != "QAEngineer")
            .Select(a => a with
            {
                EmployeeId = variant == "binding" && a.AgentKey == "SoftwareEngineer" ? "other-employee" : a.EmployeeId,
                Status = WorkAssignmentStatus.Planned
            }).ToArray();
        var work = WorkItem.Create(original.Id, original.OrganizationId, original.Objective, original.ResourceScope).RecordPlan(assignments);
        foreach (var assignment in assignments)
        {
            work = work.StartAssignment(assignment.AssignmentId);
            work = work.FinishAssignment(assignment.AssignmentId, WorkAssignmentStatus.Completed);
        }
        return work;
    }
}

internal sealed class ApprovalFixture
{
    internal const string Owner = "owner";
    internal readonly ApprovalClock Clock = new();
    internal readonly ApprovalJournal Journal = new();
    internal HumanApprovalAuthority Authority { get; }
    internal HumanApprovalTarget Target { get; }
    internal WorkItemSnapshot? Current { get; set; }

    internal ApprovalFixture(string variant = "", string owner = Owner)
    {
        var source = new SyntheticEmployeeDirectoryStore().Load();
        var directory = new EmployeeDirectory(source.OrganizationId, source.Employees.Select(e =>
            new Employee(e.Id, e.Role, variant != "inactive-engineer" || e.AgentKey != "SoftwareEngineer" ? variant != "inactive-qa" || e.AgentKey != "QAEngineer" : false, e.ConfiguredCapabilities)));
        var scope = new PilotResourceScope(source.OrganizationId, "site", "repo", new string('a', 40), "engineering", "qa");
        var id = Guid.NewGuid();
        Target = new(HumanApprovalTarget.ReleaseHandoffAction, source.OrganizationId, id, scope.RepositoryId, scope.RepositoryRevision, new string('b', 40), new string('c', 64));
        var real = new InMemoryExecutionLifecycleStore(Clock);
        var purpose = variant == "purpose" ? AdvisoryExecutionPurpose.IncidentInvestigation : AdvisoryExecutionPurpose.Delegation;
        var origin = variant == "origin" ? "other" : string.IsNullOrWhiteSpace(owner) ? Owner : owner;
        real.Start(id, purpose, new WorkItemSeed(source.OrganizationId, "synthetic") { ResourceScope = scope }, new AdvisoryExecutionOrigin(origin, purpose));
        if (purpose == AdvisoryExecutionPurpose.Delegation)
        {
            var roles = variant switch
            {
                "no-engineer" => new[] { "QAEngineer" },
                "no-qa" => new[] { "SoftwareEngineer" },
                "qa-first" => new[] { "QAEngineer", "SoftwareEngineer" },
                "qa-before-final-engineering" => new[]
                {
                    "SoftwareEngineer",
                    "QAEngineer",
                    "SoftwareEngineer"
                },
                "intermediate-qa" => new[]
                {
                    "SoftwareEngineer",
                    "QAEngineer",
                    "SoftwareEngineer",
                    "QAEngineer"
                },
                _ => new[] { "SoftwareEngineer", "QAEngineer" }
            };
            var assignments = roles.Select((role, i) => new WorkAssignment(Guid.NewGuid(), i + 1, source.RequireActive("CTO").Id,
                (variant == "wrong-engineer" && role == "SoftwareEngineer") || (variant == "wrong-qa" && role == "QAEngineer") ? "incorrect-employee" : source.RequireActive(role).Id,
                role, "Synthetic", "Synthetic", ["criterion"], [], WorkAssignmentStatus.Planned)).ToArray();
            real.RecordPlan(id, assignments);
            if (variant != "incomplete")
                foreach (var assignment in assignments)
                {
                    real.StartAssignment(id, assignment.AssignmentId);
                    real.FinishAssignment(id, assignment.AssignmentId, WorkAssignmentStatus.Completed);
                }
        }
        if (variant != "running" && variant != "incomplete")
        {
            var status = variant == "failed" ? ExecutionLifecycleStatus.Failed : variant == "cancelled" ? ExecutionLifecycleStatus.Cancelled : ExecutionLifecycleStatus.Completed;
            var reason = status == ExecutionLifecycleStatus.Failed ? ExecutionLifecycleReason.ExecutionException : status == ExecutionLifecycleStatus.Cancelled ? ExecutionLifecycleReason.Cancellation : ExecutionLifecycleReason.AdvisoryCompleted;
            real.Transition(id, status, reason);
        }
        Current = real.GetWorkItem(id);
        if (variant == "incomplete")
        {
            var completed = ExecutionLifecycle.Start(id, Clock.GetUtcNow()).Transition(ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted, Clock.GetUtcNow());
            Current = Current! with { Execution = Current!.Execution with { State = completed } };
        }
        var store = new Mock<IExecutionLifecycleStore>();
        store.Setup(s => s.GetWorkItem(It.IsAny<Guid>())).Returns((Guid key) =>
        {
            if (variant == "store-failure") throw new InvalidOperationException("synthetic failure");
            return key == id ? Current : null;
        });
        Authority = new(directory, store.Object, new ApprovedPilotResources(variant == "no-scope" ? null : scope), Journal, Clock, owner);
    }

    internal HumanApproval Create(HumanApprovalTarget? target = null) => Authority.Create(target ?? Target, Owner, TestContext.Current.CancellationToken);
    internal HumanApproval Advance(HumanApproval approval, HumanApprovalStatus next, string actor = Owner) => Authority.Advance(approval.ApprovalId, approval.Target, next, actor, TestContext.Current.CancellationToken);
    internal void Denied(string reason, Action operation)
    {
        Assert.Equal(reason, Assert.Throws<InvalidOperationException>(operation).Message);
        Assert.Equal(reason, Journal.Entries[^1].Reason);
        Assert.Equal(ToolAuditOutcome.Denied, Journal.Entries[^1].Outcome);
    }
}

internal sealed class ApprovalClock : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class ApprovalJournal : IToolAuditJournal
{
    internal List<ToolAuditEntry> Entries { get; } = [];
    internal string? FailReason { get; set; }
    public void Append(ToolAuditEntry entry)
    {
        if (entry.Reason == FailReason) throw new AuditFailureException();
        Entries.Add(entry);
    }
    public IReadOnlyList<ToolAuditEntry> GetEntries() => Entries.ToArray();
}

internal sealed class AuditFailureException : Exception;
