using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Security;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using Organization.Application.Services.Incidents;

namespace Organization.Application.Services.Security;

public sealed class HumanApprovalAuthority(
    EmployeeDirectory directory,
    IExecutionLifecycleStore lifecycleStore,
    ApprovedPilotResources approvedResources,
    IToolAuditJournal journal,
    TimeProvider timeProvider,
    string trustedOperatorSubject,
    IncidentPilotCoordinator? incidentPilot = null)
{
    public const string PolicyVersion =
        "SEC-006-v1";

    public static readonly TimeSpan ApprovalLifetime =
        TimeSpan.FromMinutes(15);

    private readonly object _sync = new();

    private readonly Dictionary<Guid, HumanApproval>
        _approvals = [];

    private DateTimeOffset _lastObservedUtc =
        DateTimeOffset.MinValue;

    public HumanApproval Create(
        HumanApprovalTarget? target,
        string authenticatedSubject,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var now = GetCurrentTime();

            EnsureOwner(
                authenticatedSubject,
                now);

            if (target is null || !target.IsValid())
            {
                throw Deny(
                    null,
                    "InvalidApprovalTarget",
                    now);
            }

            EnsureCurrentAuthority(
                target,
                null,
                now);

            if (_approvals.Values.Any(
                    approval => approval.Target == target))
            {
                throw Deny(
                    null,
                    "ApprovalAlreadyExists",
                    now);
            }

            var approval = new HumanApproval(
                ApprovalId: Guid.NewGuid(),
                ActionId: Guid.NewGuid(),
                Target: target,
                RequestedBy: authenticatedSubject,
                ApprovedBy: null,
                PolicyVersion: PolicyVersion,
                CreatedAtUtc: now,
                ExpiresAtUtc: now.Add(ApprovalLifetime),
                ChangedAtUtc: now,
                ApprovedAtUtc: null,
                Status: HumanApprovalStatus.Pending);

            cancellationToken.ThrowIfCancellationRequested();

            Record(
                approval,
                ToolAuditOutcome.Completed,
                "ApprovalPending",
                now);

            _approvals.Add(
                approval.ApprovalId,
                approval);

            return approval;
        }
    }

    public HumanApproval Advance(
        Guid approvalId,
        HumanApprovalTarget? target,
        HumanApprovalStatus next,
        string authenticatedSubject,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var now = GetCurrentTime();

            EnsureOwner(
                authenticatedSubject,
                now);

            if (!_approvals.TryGetValue(
                    approvalId,
                    out var approval))
            {
                throw Deny(
                    null,
                    "ApprovalUnknown",
                    now);
            }

            if (target != approval.Target)
            {
                throw Deny(
                    approval,
                    "ApprovalBindingMismatch",
                    now);
            }

            if (!StringComparer.Ordinal.Equals(
                    approval.PolicyVersion,
                    PolicyVersion))
            {
                throw Deny(
                    approval,
                    "ApprovalPolicyMismatch",
                    now);
            }

            if (approval.IsExpired(now))
            {
                throw Deny(
                    approval,
                    "ApprovalExpired",
                    now);
            }

            if (!approval.CanTransitionTo(next))
            {
                throw Deny(
                    approval,
                    "ApprovalTransitionDenied",
                    now);
            }

            if (next is
                    HumanApprovalStatus.Approved or
                    HumanApprovalStatus.Consumed)
            {
                EnsureCurrentAuthority(
                    approval.Target,
                    approval,
                    now);
            }

            var updated = approval with
            {
                Status = next,

                ChangedAtUtc = now,

                ApprovedBy =
                    next == HumanApprovalStatus.Approved
                        ? authenticatedSubject
                        : approval.ApprovedBy,

                ApprovedAtUtc =
                    next == HumanApprovalStatus.Approved
                        ? now
                        : approval.ApprovedAtUtc
            };

            var reason = next switch
            {
                HumanApprovalStatus.Approved =>
                    "ApprovalApproved",

                HumanApprovalStatus.Rejected =>
                    "ApprovalRejected",

                HumanApprovalStatus.Revoked =>
                    "ApprovalRevoked",

                HumanApprovalStatus.Consumed =>
                    "ApprovalConsumed",

                _ => throw new InvalidOperationException(
                    "Unsupported approval transition.")
            };

            cancellationToken.ThrowIfCancellationRequested();

            Record(
                updated,
                next == HumanApprovalStatus.Consumed
                    ? ToolAuditOutcome.Authorized
                    : ToolAuditOutcome.Completed,
                reason,
                now);

            _approvals[approvalId] = updated;

            return updated;
        }
    }

    private void EnsureOwner(
        string authenticatedSubject,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(
                trustedOperatorSubject) ||
            !StringComparer.Ordinal.Equals(
                authenticatedSubject,
                trustedOperatorSubject))
        {
            throw Deny(
                null,
                "ApprovalOwnerRequired",
                now);
        }
    }

    private void EnsureCurrentAuthority(
        HumanApprovalTarget target,
        HumanApproval? approval,
        DateTimeOffset now)
    {
        string? denial;

        try
        {
            denial = GetAuthorityDenialReason(target);
        }
        catch
        {
            denial = "ApprovalPolicyUnavailable";
        }

        if (denial is not null)
        {
            throw Deny(
                approval,
                denial,
                now);
        }
    }

    private string? GetAuthorityDenialReason(
        HumanApprovalTarget target)
    {
        var approvedScope =
            approvedResources.Scope;

        if (approvedScope is null)
        {
            return "ApprovalResourceAuthorityUnavailable";
        }

        var work =
            lifecycleStore.GetWorkItem(
                target.ExecutionId);

        if (work is null ||
            work.Work.Id != target.ExecutionId ||
            work.Execution.State.ExecutionId !=
                target.ExecutionId ||
            work.Execution.State.Status !=
                ExecutionLifecycleStatus.Completed ||
            work.Execution.Purpose !=
                AdvisoryExecutionPurpose.Delegation ||
            !StringComparer.Ordinal.Equals(
                work.Execution.InitiatingPrincipal,
                trustedOperatorSubject))
        {
            return "ApprovalWorkNotEligible";
        }

        if (!StringComparer.Ordinal.Equals(
                target.OrganizationId,
                directory.OrganizationId) ||
            !StringComparer.Ordinal.Equals(
                target.OrganizationId,
                work.Work.OrganizationId) ||
            !StringComparer.Ordinal.Equals(
                target.OrganizationId,
                approvedScope.OrganizationId))
        {
            return "ApprovalOrganizationMismatch";
        }

        if (work.Work.ResourceScope != approvedScope ||
            !StringComparer.Ordinal.Equals(
                target.RepositoryId,
                approvedScope.RepositoryId) ||
            !StringComparer.Ordinal.Equals(
                target.BaseRevision,
                approvedScope.RepositoryRevision))
        {
            return "ApprovalResourceScopeMismatch";
        }

        var assignments = work.Work.Assignments;

        if (!work.Work.PlanRecorded ||
            assignments.IsDefaultOrEmpty ||
            assignments.Any(assignment =>
                assignment.Status !=
                    WorkAssignmentStatus.Completed))
        {
            return "ApprovalAssignmentsIncomplete";
        }

        var engineerAssignments = assignments
            .Where(assignment =>
                assignment.AgentKey ==
                    "SoftwareEngineer")
            .ToArray();

        var qaAssignments = assignments
            .Where(assignment =>
                assignment.AgentKey ==
                    "QAEngineer")
            .ToArray();

        if (engineerAssignments.Length == 0 ||
            qaAssignments.Length == 0)
        {
            return "ApprovalRequiredRolesMissing";
        }

        var engineer =
            directory.RequireActive("SoftwareEngineer");

        var qa =
            directory.RequireActive("QAEngineer");

        if (engineerAssignments.Any(assignment =>
                assignment.EmployeeId != engineer.Id) ||
            qaAssignments.Any(assignment =>
                assignment.EmployeeId != qa.Id) ||
            qaAssignments.Max(assignment =>
                assignment.Sequence) <=
            engineerAssignments.Max(assignment =>
                assignment.Sequence))
        {
            return "ApprovalRoleBindingMismatch";
        }

        if (incidentPilot?.RequiresIntegratedHandoff == true)
        {
            var assessment =
                incidentPilot.Assess(target.ExecutionId);

            if (assessment?.ApprovalTarget is null ||
                assessment.ApprovalTarget != target)
            {
                return "ApprovalVerifiedAssessmentRequired";
            }
        }

        return null;
    }

    private DateTimeOffset GetCurrentTime()
    {
        var now = timeProvider.GetUtcNow();

        if (now > _lastObservedUtc)
        {
            _lastObservedUtc = now;
        }

        return _lastObservedUtc;
    }

    private InvalidOperationException Deny(
        HumanApproval? approval,
        string reason,
        DateTimeOffset now)
    {
        Record(
            approval,
            ToolAuditOutcome.Denied,
            reason,
            now);

        return new InvalidOperationException(reason);
    }

    private void Record(
        HumanApproval? approval,
        ToolAuditOutcome outcome,
        string reason,
        DateTimeOffset now)
    {
        journal.Append(
            new ToolAuditEntry(
                InvocationId:
                    approval?.ApprovalId ?? Guid.NewGuid(),

                OccurredAtUtc: now,

                OrganizationId:
                    approval?.Target.OrganizationId,

                EmployeeId: null,

                AgentKey: null,

                ExecutionId:
                    approval?.Target.ExecutionId,

                AssignmentId: null,

                ToolName: "HumanApproval",

                ResourceId:
                    approval?.Target.RepositoryId,

                Outcome: outcome,

                Reason: reason,

                PolicyVersion: PolicyVersion)
            {
                Approval = approval
            });
    }
}