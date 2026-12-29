using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Assessment;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace Organization.Application.Services.Incidents;

public sealed record IncidentPilotAssessment(
    IncidentTriageResult Triage,
    WorkAssessmentResult? Assessment,
    HumanApprovalTarget? ApprovalTarget,
    string Reason);

public sealed class IncidentPilotCoordinator(
    ApprovedPilotResources approvedResources,
    IncidentTriageService triageService,
    IExecutionLifecycleStore lifecycleStore,
    EngineeringWorkspaceService engineeringWorkspace,
    IndependentQaService qaService,
    WorkAssessmentService assessmentService,
    IToolAuditEvidenceReader auditReader,
    TimeProvider timeProvider,
    string trustedOperatorSubject,
    IWebsiteDiagnosticEvidenceReader? monitoringReader = null,
    bool qaConfigurationPresent = false)
{
    public const string PolicyVersion = "ORG-001-v1";

    private const int MaximumIncidents = 32;

    private readonly object _sync = new();

    private readonly Dictionary<Guid, IncidentBinding>
        _incidents = [];

    public bool RequiresIntegratedHandoff =>
        monitoringReader is not null ||
        qaConfigurationPresent;

    public bool IsConfigured =>
        approvedResources.Scope is not null &&
        monitoringReader is not null &&
        qaService.IsConfigured;

    public async Task<IncidentTriageResult> AdmitAsync(
        Guid executionId,
        AdvisoryExecutionOrigin? origin,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var scope = approvedResources.Scope;

        if (!IsConfigured ||
            scope is null ||
            origin is null ||
            origin.Purpose !=
                AdvisoryExecutionPurpose.Delegation ||
            string.IsNullOrWhiteSpace(
                trustedOperatorSubject) ||
            origin.InitiatingPrincipal !=
                trustedOperatorSubject)
        {
            throw new InvalidOperationException(
                "Integrated incident authority unavailable.");
        }

        var work = lifecycleStore.GetWorkItem(executionId);

        if (work is null ||
            work.Work.ResourceScope != scope ||
            work.Execution.State.Status !=
                ExecutionLifecycleStatus.Running ||
            work.Execution.InitiatingPrincipal !=
                trustedOperatorSubject)
        {
            throw new InvalidOperationException(
                "Incident execution is not authorized.");
        }

        lock (_sync)
        {
            if (_incidents.ContainsKey(executionId) ||
                _incidents.Count >= MaximumIncidents)
            {
                throw new InvalidOperationException(
                    "Incident admission capacity unavailable.");
            }
        }

        var observation =
            await monitoringReader!.ReadLatestAsync(
                scope.OrganizationId,
                scope.WebsiteId,
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (observation is null ||
            observation.ObservedAtUtc >
                timeProvider.GetUtcNow())
        {
            throw new InvalidOperationException(
                "Trusted monitoring evidence unavailable.");
        }

        var triage = triageService.Triage(observation);

        // This is the bounded remediation workflow.
        // Healthy or inconclusive observations do not
        // authorize an engineering remediation incident.
        if (observation.Outcome is not
            (WebsiteObservationOutcome.Degraded or
             WebsiteObservationOutcome.Unavailable))
        {
            throw new InvalidOperationException(
                "Observation does not authorize remediation.");
        }

        var current = lifecycleStore.GetWorkItem(executionId);

        if (current is null ||
            current.Work.ResourceScope != scope ||
            current.Execution.State.Status !=
                ExecutionLifecycleStatus.Running ||
            current.Execution.InitiatingPrincipal !=
                trustedOperatorSubject)
        {
            throw new InvalidOperationException(
                "Incident authority changed.");
        }

        lock (_sync)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_incidents.Count >= MaximumIncidents ||
                _incidents.ContainsKey(executionId) ||
                _incidents.Values.Any(binding =>
                    binding.Triage.Observation.ObservationId ==
                        observation.ObservationId))
            {
                throw new InvalidOperationException(
                    "Duplicate or unavailable incident admission.");
            }

            if (monitoringReader is
                ICorrelatedIncidentEvidenceReader correlatedReader &&
                !correlatedReader.TryClaimIncident(
                observation,
                executionId,
                cancellationToken))
            {
                throw new InvalidOperationException(
                    "Correlated incident admission denied.");
            }

            _incidents.Add(
                executionId,
                new IncidentBinding(scope, triage));
        }

        return triage;
    }

    // Trusted in-process retrieval by the governed
    // diagnostic terminal. Not exposed as an agent tool.
    public IncidentObservation? FindObservation(
        Guid executionId)
    {
        return FindBinding(executionId)?.Triage.Observation;
    }

    public bool HasStageEvidence(
        Guid executionId,
        WorkAssignment assignment)
    {
        try
        {
            var binding = FindBinding(executionId);
            var work = lifecycleStore.GetWorkItem(executionId);

            if (binding is null ||
                work is null ||
                binding.Scope != approvedResources.Scope ||
                work.Work.ResourceScope != binding.Scope)
            {
                return false;
            }

            var actual = work.Work.Assignments
                .SingleOrDefault(item =>
                    item.AssignmentId ==
                        assignment.AssignmentId);

            if (actual is null ||
                actual.EmployeeId != assignment.EmployeeId ||
                actual.AgentKey != assignment.AgentKey ||
                actual.Status is not
                    (WorkAssignmentStatus.Running or
                     WorkAssignmentStatus.Completed))
            {
                return false;
            }

            var scope = binding.Scope;

            if (assignment.AgentKey == "SRE")
            {
                return HasDiagnosticAudit(
                    executionId,
                    assignment,
                    scope);
            }

            var candidate =
                engineeringWorkspace.FindCandidate(
                    executionId);

            var engineer = work.Work.Assignments
                .SingleOrDefault(item =>
                    item.AgentKey == "SoftwareEngineer");

            if (candidate is null ||
                engineer is null ||
                candidate.Data.ExecutionId != executionId ||
                candidate.Data.AssignmentId !=
                    engineer.AssignmentId ||
                candidate.Data.EmployeeId !=
                    engineer.EmployeeId ||
                candidate.Data.OrganizationId !=
                    scope.OrganizationId ||
                candidate.Data.RepositoryId !=
                    scope.RepositoryId ||
                candidate.Data.WorkspaceId !=
                    scope.EngineerWorkspaceId ||
                candidate.Data.BaseRevision !=
                    scope.RepositoryRevision)
            {
                return false;
            }

            if (assignment.AgentKey == "SoftwareEngineer")
            {
                return assignment.AssignmentId ==
                    candidate.Data.AssignmentId;
            }

            if (assignment.AgentKey != "QAEngineer")
            {
                return false;
            }

            var record = qaService.FindRecord(
                executionId,
                assignment.AssignmentId);

            if (record is null)
            {
                return false;
            }

            var evidence = record.Evidence;

            return evidence.QaAssignmentId ==
                       assignment.AssignmentId &&
                   evidence.QaEmployeeId ==
                       assignment.EmployeeId &&
                   evidence.QaWorkspaceId ==
                       scope.QaWorkspaceId &&
                   evidence.Target.ExecutionId ==
                       executionId &&
                   evidence.Target.OrganizationId ==
                       scope.OrganizationId &&
                   evidence.Target.RepositoryId ==
                       scope.RepositoryId &&
                   evidence.Target.BaseRevision ==
                       scope.RepositoryRevision &&
                   evidence.ValidationInvocationId !=
                       Guid.Empty &&
                   record.Report.CandidateEvidenceSha256 ==
                       candidate.EvidenceSha256 &&
                   record.Report.MaterializedContentSha256 ==
                       candidate.Data.AfterSha256;
        }
        catch
        {
            return false;
        }
    }

    public IncidentPilotAssessment? Assess(
        Guid executionId)
    {
        var binding = FindBinding(executionId);

        if (binding is null)
        {
            return null;
        }

        IncidentPilotAssessment Blocked(string reason) =>
            new(
                binding.Triage,
                null,
                null,
                reason);

        var work = lifecycleStore.GetWorkItem(executionId);

        if (!IsConfigured ||
            work is null ||
            binding.Scope != approvedResources.Scope ||
            work.Work.ResourceScope != binding.Scope ||
            work.Execution.State.Status !=
                ExecutionLifecycleStatus.Completed ||
            work.Execution.InitiatingPrincipal !=
                trustedOperatorSubject)
        {
            return Blocked(
                "CompletedTrustedIncidentRequired");
        }

        var assignments = work.Work.Assignments
            .OrderBy(item => item.Sequence)
            .ToArray();

        if (!assignments.Select(item => item.AgentKey)
            .SequenceEqual(
                new[]
                {
                    "SRE",
                    "SoftwareEngineer",
                    "QAEngineer"
                }) ||
            assignments.Any(item =>
                item.Status !=
                    WorkAssignmentStatus.Completed ||
                !HasStageEvidence(executionId, item)))
        {
            return Blocked(
                "IncidentStageEvidenceIncomplete");
        }

        var qaAssignment = assignments[^1];

        var evidence = qaService.GetVerifiedEvidence(
            executionId,
            qaAssignment.AssignmentId);

        if (evidence is null)
        {
            return Blocked(
                "IndependentQaEvidenceMissing");
        }

        var assessment =
            assessmentService.Assess(evidence.Target);

        var approvalTarget =
            assessment.Disposition ==
                WorkAssessmentDisposition.CriteriaSatisfied &&
            assessment.Target == evidence.Target &&
            assessment.QaAssignmentId ==
                evidence.QaAssignmentId &&
            assessment.ValidationInvocationId ==
                evidence.ValidationInvocationId
                ? evidence.Target
                : null;

        return new IncidentPilotAssessment(
            binding.Triage,
            assessment,
            approvalTarget,
            assessment.Reason);
    }

    private bool HasDiagnosticAudit(
        Guid executionId,
        WorkAssignment assignment,
        PilotResourceScope scope)
    {
        var snapshot = auditReader.GetEvidence();

        if (!ToolAuditEvidenceIntegrity.Verify(snapshot))
        {
            return false;
        }

        return snapshot.Entries
            .Select(item => item.Entry)
            .GroupBy(entry => entry.InvocationId)
            .Any(group =>
            {
                var entries = group.ToArray();

                return entries.Length == 2 &&
                    entries[0].Outcome ==
                        ToolAuditOutcome.Authorized &&
                    entries[0].Reason == "PolicyAllowed" &&
                    entries[1].Outcome ==
                        ToolAuditOutcome.Completed &&
                    entries[1].Reason == "ReadCompleted" &&
                    entries.All(entry =>
                        entry.ExecutionId == executionId &&
                        entry.AssignmentId ==
                            assignment.AssignmentId &&
                        entry.EmployeeId ==
                            assignment.EmployeeId &&
                        entry.AgentKey == "SRE" &&
                        entry.OrganizationId ==
                            scope.OrganizationId &&
                        entry.ResourceId ==
                            scope.WebsiteId &&
                        entry.ToolName ==
                            ResourceReadOperation
                                .ReadWebsiteDiagnostics
                                .ToString() &&
                        entry.PolicyVersion ==
                            ResourceAuthorization.PolicyVersion);
            });
    }

    private IncidentBinding? FindBinding(Guid executionId)
    {
        lock (_sync)
        {
            return _incidents.GetValueOrDefault(
                executionId);
        }
    }

    private sealed record IncidentBinding(
        PilotResourceScope Scope,
        IncidentTriageResult Triage);
}