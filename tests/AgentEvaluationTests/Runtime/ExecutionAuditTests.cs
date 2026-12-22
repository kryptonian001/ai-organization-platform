using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Runtime;
using Organization.Application.Services.Runtime;
using Organization.Contracts.Runtime;
using Organization.Contracts.Usage;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Organization.Infrastructure.Usage;

namespace AgentEvaluationTests.Runtime;

public sealed class ExecutionAuditTests
{
    private static readonly DateTimeOffset InitialTime =
        new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static WorkAssignment Assignment(
        int sequence,
        string employeeId,
        string title = "Investigate synthetic issue") =>
        new(
            Guid.NewGuid(),
            sequence,
            "employee-cto",
            employeeId,
            employeeId[(employeeId.LastIndexOf('-') + 1)..],
            title,
            "Synthetic assignment objective",
            ["Synthetic acceptance criterion"],
            ["Synthetic constraint"],
            WorkAssignmentStatus.Planned);

    private static void Admit(
        InMemoryExecutionLifecycleStore store,
        Guid executionId,
        string organizationId = "synthetic-organization",
        string principal = "local-human-operator") =>
        store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(organizationId, "Investigate synthetic incident"),
            new AdvisoryExecutionOrigin(
                principal,
                AdvisoryExecutionPurpose.Delegation));

    private static TokenUsageRecord Usage(
        Guid requestId,
        Guid executionId,
        Guid? assignmentId,
        string employeeId,
        string? organizationId,
        UsageExecutionStatus status) =>
        new(
            RequestId: requestId,
            ExecutionId: executionId,
            AssignmentId: assignmentId,
            AgentName: employeeId,
            Provider: "synthetic-provider",
            RequestedModel: "synthetic-model",
            ActualModel: null,
            InputTokens: null,
            OutputTokens: null,
            TotalTokens: null,
            CachedInputTokens: null,
            StartedAt: InitialTime,
            CompletedAt: InitialTime.AddSeconds(1),
            Duration: TimeSpan.FromSeconds(1),
            Status: status,
            ErrorType: null,
            IsStreaming: false,
            EmployeeIdentity: employeeId,
            OrganizationIdentity: organizationId);

    [Fact]
    public void RUN_AUDIT_001_SuccessfulDelegationPreservesAuditHistory()
    {
        var clock = new ManualTimeProvider(InitialTime);
        var store = new InMemoryExecutionLifecycleStore(clock);
        var executionId = Guid.NewGuid();
        var assignment = Assignment(1, "employee-sre");

        Admit(store, executionId);
        var admissionSnapshot = store.GetAuditTrail(executionId);
        store.RecordPlan(executionId, [assignment]);
        var planSnapshot = store.GetAuditTrail(executionId);
        store.StartAssignment(executionId, assignment.AssignmentId);
        var startSnapshot = store.GetAuditTrail(executionId);
        store.FinishAssignment(
            executionId,
            assignment.AssignmentId,
            WorkAssignmentStatus.Completed);
        var finishSnapshot = store.GetAuditTrail(executionId);
        store.Transition(
            executionId,
            ExecutionLifecycleStatus.Completed,
            ExecutionLifecycleReason.AdvisoryCompleted);
        var events = store.GetAuditTrail(executionId);

        Assert.Equal(
            new[]
            {
                ExecutionAuditKind.ExecutionAdmitted,
                ExecutionAuditKind.PlanRecorded,
                ExecutionAuditKind.AssignmentStarted,
                ExecutionAuditKind.AssignmentFinished,
                ExecutionAuditKind.LifecycleChanged
            },
            events.Select(entry => entry.Kind));
        Assert.Equal(Enumerable.Range(1, 5).Select(value => (long)value),
            events.Select(entry => entry.Sequence));
        Assert.Equal(
            new[]
            {
                ExecutionLifecycleStatus.Running,
                ExecutionLifecycleStatus.Running,
                ExecutionLifecycleStatus.Running,
                ExecutionLifecycleStatus.Running,
                ExecutionLifecycleStatus.Completed
            },
            events.Select(entry => entry.LifecycleStatus));
        Assert.All(events, entry =>
        {
            Assert.Equal(executionId, entry.ExecutionId);
            Assert.Equal(executionId, entry.WorkItemId);
            Assert.Equal("synthetic-organization", entry.OrganizationId);
            Assert.Equal(AdvisoryExecutionPurpose.Delegation, entry.Purpose);
            Assert.Equal("local-human-operator", entry.InitiatingPrincipal);
            Assert.False(entry.IsAccepted);
        });
        Assert.Equal(
            new Guid?[]
            {
                null,
                null,
                assignment.AssignmentId,
                assignment.AssignmentId,
                null
            },
            events.Select(entry => entry.ChangedAssignmentId));
        Assert.Equal(ExecutionLifecycleStatus.Completed, events[^1].LifecycleStatus);
        Assert.Equal(WorkAssignmentStatus.Planned,
            Assert.Single(planSnapshot[^1].Assignments).Status);
        Assert.Equal(WorkAssignmentStatus.Running,
            Assert.Single(startSnapshot[^1].Assignments).Status);
        Assert.Equal(WorkAssignmentStatus.Completed,
            Assert.Single(finishSnapshot[^1].Assignments).Status);
        Assert.Empty(admissionSnapshot[^1].Assignments);
        Assert.Equal(ExecutionAuditKind.ExecutionAdmitted, admissionSnapshot[^1].Kind);
        Assert.Equal(WorkAssignmentStatus.Planned,
            Assert.Single(planSnapshot[^1].Assignments).Status);
        var plannedAssignment = Assert.Single(events[1].Assignments);
        Assert.Equal(assignment.AssignedByEmployeeId, plannedAssignment.AssignedByEmployeeId);
        Assert.Equal(assignment.EmployeeId, plannedAssignment.EmployeeId);
        Assert.Equal(assignment.AssignmentId, plannedAssignment.AssignmentId);
        Assert.Equal(WorkAssignmentStatus.Planned, plannedAssignment.Status);
        Assert.Equal(WorkAssignmentStatus.Running,
            Assert.Single(events[2].Assignments).Status);
        Assert.Equal(WorkAssignmentStatus.Completed,
            Assert.Single(events[3].Assignments).Status);
        Assert.Equal(WorkAssignmentStatus.Completed,
            Assert.Single(events[^1].Assignments).Status);

        var snapshot = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(ExecutionLifecycleStatus.Completed, snapshot.Execution.State.Status);
        Assert.Equal(executionId, snapshot.Work.ExecutionId);
        Assert.Equal(assignment.AssignedByEmployeeId,
            Assert.Single(snapshot.Work.Assignments).AssignedByEmployeeId);
        Assert.False(snapshot.Work.IsAccepted);
    }

    [Fact]
    public void RUN_AUDIT_002_FailurePreservesEscalationAndUnexecutedAssignments()
    {
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var executionId = Guid.NewGuid();
        var assignments = new[]
        {
            Assignment(1, "employee-sre"),
            Assignment(2, "employee-software"),
            Assignment(3, "employee-qa")
        };
        Admit(store, executionId);
        store.RecordPlan(executionId, assignments);
        store.StartAssignment(executionId, assignments[0].AssignmentId);
        store.FinishAssignment(
            executionId,
            assignments[0].AssignmentId,
            WorkAssignmentStatus.Failed,
            EscalationReason.EmployeeRequestDenied);
        var failureSnapshot = store.GetAuditTrail(executionId);
        store.Transition(
            executionId,
            ExecutionLifecycleStatus.Failed,
            ExecutionLifecycleReason.UnsuccessfulResult);
        var events = store.GetAuditTrail(executionId);

        var failure = Assert.Single(events, entry =>
            entry.Kind == ExecutionAuditKind.AssignmentFinished);
        var assignmentEscalation = Assert.Single(failure.Escalations,
            escalation => escalation.AssignmentId == assignments[0].AssignmentId);
        Assert.Equal(EscalationReason.EmployeeRequestDenied, assignmentEscalation.Reason);
        Assert.Equal(ReportingAuthorityKind.Employee, assignmentEscalation.TargetKind);
        Assert.Equal(assignments[0].EmployeeId, assignmentEscalation.RelatedEmployeeId);
        Assert.Equal(assignments[0].AssignedByEmployeeId, assignmentEscalation.TargetEmployeeId);
        Assert.Equal(EscalationReason.EmployeeRequestDenied,
            Assert.Single(failureSnapshot[^1].Escalations).Reason);

        var terminal = Assert.Single(events, entry =>
            entry.Kind == ExecutionAuditKind.LifecycleChanged);
        Assert.Equal(ExecutionLifecycleStatus.Failed, terminal.LifecycleStatus);
        Assert.Equal(
            new[]
            {
                WorkAssignmentStatus.Failed,
                WorkAssignmentStatus.NotExecuted,
                WorkAssignmentStatus.NotExecuted
            },
            terminal.Assignments.Select(assignment => assignment.Status));
        Assert.Contains(terminal.Escalations, escalation =>
            escalation.TargetKind == ReportingAuthorityKind.HumanOwner &&
            escalation.Reason == EscalationReason.HumanReviewRequired);

        var snapshot = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(ExecutionLifecycleStatus.Failed, snapshot.Execution.State.Status);
        Assert.False(snapshot.Work.IsAccepted);
        Assert.Contains(snapshot.Work.Escalations, escalation =>
            escalation.TargetKind == ReportingAuthorityKind.HumanOwner &&
            escalation.Reason == EscalationReason.HumanReviewRequired);
    }

    [Fact]
    public void RUN_AUDIT_003_CancellationAndClockRollbackPreserveOrdering()
    {
        var clock = new ManualTimeProvider(InitialTime);
        var store = new InMemoryExecutionLifecycleStore(clock);
        var executionId = Guid.NewGuid();
        var assignments = new[]
        {
            Assignment(1, "employee-sre"),
            Assignment(2, "employee-software")
        };

        Admit(store, executionId);
        clock.SetUtcNow(InitialTime.AddHours(1));
        store.RecordPlan(executionId, assignments);
        clock.SetUtcNow(InitialTime.AddHours(2));
        store.StartAssignment(executionId, assignments[0].AssignmentId);
        var earlierSnapshot = store.GetAuditTrail(executionId);
        clock.SetUtcNow(InitialTime.AddMinutes(-1));
        store.Transition(
            executionId,
            ExecutionLifecycleStatus.Cancelled,
            ExecutionLifecycleReason.Cancellation);
        var events = store.GetAuditTrail(executionId);

        Assert.Equal(Enumerable.Range(1, events.Length).Select(value => (long)value),
            events.Select(entry => entry.Sequence));
        Assert.All(events.Zip(events.Skip(1),
                (current, next) => next.OccurredAtUtc >= current.OccurredAtUtc),
            isMonotonic => Assert.True(isMonotonic));
        Assert.Equal(InitialTime.AddHours(2), events[^1].OccurredAtUtc);
        Assert.Equal(
            new[]
            {
                WorkAssignmentStatus.Cancelled,
                WorkAssignmentStatus.NotExecuted
            },
            events[^1].Assignments.Select(assignment => assignment.Status));
        Assert.Equal(3, earlierSnapshot.Length);
        Assert.Collection(
            earlierSnapshot[^1].Assignments,
            first =>
            {
                Assert.Equal(assignments[0].AssignmentId,
                    first.AssignmentId);

                Assert.Equal(WorkAssignmentStatus.Running,
                    first.Status);
            },
            second =>
            {
                Assert.Equal(assignments[1].AssignmentId,
                    second.AssignmentId);

                Assert.Equal(WorkAssignmentStatus.Planned,
                    second.Status);
            });
        Assert.Equal(WorkAssignmentStatus.Planned,
            earlierSnapshot[1].Assignments[1].Status);
        Assert.Equal(ExecutionLifecycleStatus.Cancelled,
            Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId)).Execution.State.Status);
    }

    [Fact]
    public void RUN_AUDIT_004_RejectedMutationsDoNotCreateSuccessfulAuditEvidence()
    {
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var rejectedAdmissionId = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => store.Start(
            rejectedAdmissionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(string.Empty, "Invalid organization")));
        Assert.Empty(store.GetAuditTrail(rejectedAdmissionId));
        Assert.Null(store.Get(rejectedAdmissionId));

        var executionId = Guid.NewGuid();
        Admit(store, executionId);
        var initialAudit = store.GetAuditTrail(executionId);
        var initialSnapshot = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        var duplicateIdentitySeed = new WorkItemSeed("other-organization", "Replacement objective");
        Assert.Throws<InvalidOperationException>(() => store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            duplicateIdentitySeed));

        var competingId = Guid.NewGuid();
        Assert.Throws<ExecutionBusyException>(() => store.Start(
            competingId,
            AdvisoryExecutionPurpose.IncidentInvestigation,
            new WorkItemSeed("synthetic-organization", "Competing execution")));
        Assert.Empty(store.GetAuditTrail(competingId));
        Assert.Null(store.Get(competingId));
        Assert.Equal(initialAudit.ToArray(), store.GetAuditTrail(executionId).ToArray());
        Assert.Equal(initialSnapshot, store.GetWorkItem(executionId));

        var invalidAssignment = new WorkAssignment(
            Guid.Empty,
            1,
            "employee-cto",
            "employee-sre",
            "SRE",
            "Invalid assignment",
            "Invalid assignment objective",
            ["Synthetic acceptance criterion"],
            [],
            WorkAssignmentStatus.Planned);
        Assert.Throws<InvalidOperationException>(() => store.RecordPlan(
            executionId,
            [invalidAssignment]));
        Assert.Equal(initialAudit.ToArray(), store.GetAuditTrail(executionId).ToArray());
        Assert.Equal(initialSnapshot, store.GetWorkItem(executionId));
        Assert.Equal(ExecutionLifecycleStatus.Running, store.Get(executionId)!.State.Status);

        var assignments = new[]
        {
            Assignment(1, "employee-sre"),
            Assignment(2, "employee-software")
        };
        store.RecordPlan(executionId, assignments);
        var plannedAudit = store.GetAuditTrail(executionId);
        var plannedSnapshot = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Throws<InvalidOperationException>(() => store.StartAssignment(
            executionId,
            assignments[1].AssignmentId));
        Assert.Throws<InvalidOperationException>(() => store.FinishAssignment(
            executionId,
            assignments[0].AssignmentId,
            WorkAssignmentStatus.Completed));
        Assert.Equal(plannedAudit.ToArray(), store.GetAuditTrail(executionId).ToArray());
        Assert.Equal(plannedSnapshot, store.GetWorkItem(executionId));
        Assert.Equal(ExecutionLifecycleStatus.Running, store.Get(executionId)!.State.Status);
    }

    [Fact]
    public void RUN_AUDIT_005_UsageReferencesCorrelateWithoutFabricatingAttribution()
    {
        var lifecycleStore = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        IExecutionLifecycleStore store = lifecycleStore;
        var executionId = Guid.NewGuid();
        var assignment = Assignment(1, "employee-sre");
        Admit(lifecycleStore, executionId, "organization-a");
        store.RecordPlan(executionId, [assignment]);
        var recorder = new InMemoryUsageRecorder();
        var requestIds = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToArray();
        var otherExecutionId = Guid.NewGuid();
        var unknownExecutionId = Guid.NewGuid();
        var records = new[]
        {
            Usage(requestIds[0], executionId, assignment.AssignmentId, assignment.EmployeeId,
                "organization-a", UsageExecutionStatus.Completed),
            Usage(requestIds[1], executionId, null, "employee-cto",
                "organization-a", UsageExecutionStatus.Failed),
            Usage(requestIds[2], executionId, Guid.NewGuid(), "employee-sre",
                "organization-a", UsageExecutionStatus.Completed),
            Usage(requestIds[3], executionId, assignment.AssignmentId, "employee-other",
                "organization-a", UsageExecutionStatus.Cancelled),
            Usage(requestIds[4], executionId, assignment.AssignmentId, assignment.EmployeeId,
                "organization-b", UsageExecutionStatus.Incomplete),
            Usage(requestIds[5], executionId, assignment.AssignmentId, assignment.EmployeeId,
                null, UsageExecutionStatus.Completed),
            Usage(requestIds[6], otherExecutionId, assignment.AssignmentId, assignment.EmployeeId,
                "organization-a", UsageExecutionStatus.Failed),
            Usage(requestIds[7], unknownExecutionId, null, "orphan-employee",
                "organization-a", UsageExecutionStatus.Incomplete)
        };
        foreach (var record in records)
        {
            recorder.Record(record);
        }
        var recordsBeforeRead = recorder.GetRecords();
        var reader = new ExecutionAuditReader(store, recorder);

        var report = Assert.IsType<ExecutionAuditReport>(reader.Get(executionId));
        var expectedCorrelations = new Dictionary<Guid, UsageCorrelationStatus>
        {
            [requestIds[0]] = UsageCorrelationStatus.MatchedAssignment,
            [requestIds[1]] = UsageCorrelationStatus.Unassigned,
            [requestIds[2]] = UsageCorrelationStatus.UnknownAssignment,
            [requestIds[3]] = UsageCorrelationStatus.EmployeeMismatch,
            [requestIds[4]] = UsageCorrelationStatus.OrganizationMismatch,
            [requestIds[5]] = UsageCorrelationStatus.MissingOrganization
        };
        Assert.Equal(expectedCorrelations.Count, report.UsageReferences.Length);
        Assert.Equal(expectedCorrelations.Keys.OrderBy(id => id),
            report.UsageReferences.Select(reference => reference.RequestId).OrderBy(id => id));
        foreach (var record in records.Take(6))
        {
            var reference = Assert.Single(report.UsageReferences,
                candidate => candidate.RequestId == record.RequestId);
            Assert.Equal(record.ExecutionId, reference.ExecutionId);
            Assert.Equal(record.AssignmentId, reference.AssignmentId);
            Assert.Equal(record.EmployeeIdentity, reference.EmployeeIdentity);
            Assert.Equal(record.StartedAt, reference.StartedAt);
            Assert.Equal(record.CompletedAt, reference.CompletedAt);
            Assert.Equal(record.Status, reference.Status);
            Assert.Equal(expectedCorrelations[record.RequestId], reference.CorrelationStatus);
        }

        Assert.Null(reader.Get(unknownExecutionId));
        Assert.Equal(recordsBeforeRead.ToArray(), recorder.GetRecords().ToArray());
        Assert.Equal(records.Length, recorder.GetRecords().Count);
        Assert.Equal(report.UsageReferences.Select(reference => reference.RequestId),
            Assert.IsType<ExecutionAuditReport>(reader.Get(executionId))
                .UsageReferences.Select(reference => reference.RequestId));
        Assert.Equal(recordsBeforeRead.ToArray(), recorder.GetRecords().ToArray());
    }

    [Fact]
    public void RUN_AUDIT_006_AuditProjectionExcludesSensitivePayloads()
    {
        const string objectiveSentinel = "secret-objective-7e53";
        const string titleSentinel = "secret-title-7e53";
        const string assignmentObjectiveSentinel = "secret-assignment-objective-7e53";
        const string criteriaSentinel = "secret-criteria-7e53";
        const string constraintSentinel = "secret-constraint-7e53";
        const string providerSentinel = "secret-provider-7e53";
        const string requestedModelSentinel = "secret-requested-model-7e53";
        const string actualModelSentinel = "secret-actual-model-7e53";
        const string tierSentinel = "secret-tier-7e53";
        const string providerRequestSentinel = "secret-provider-request-7e53";
        const string providerCompletionSentinel = "secret-provider-completion-7e53";
        const string errorSentinel = "secret-error-7e53";
        const string regionSentinel = "secret-region-7e53";
        const string currencySentinel = "secret-currency-7e53";
        const string retentionSentinel = "secret-retention-7e53";

        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var executionId = Guid.NewGuid();
        var assignment = Assignment(1, "employee-sre", titleSentinel) with
        {
            Objective = assignmentObjectiveSentinel,
            AcceptanceCriteria = [criteriaSentinel],
            Constraints = [constraintSentinel]
        };
        store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed("synthetic-organization", objectiveSentinel),
            new AdvisoryExecutionOrigin(
                "authorized-principal",
                AdvisoryExecutionPurpose.Delegation));
        store.RecordPlan(executionId, [assignment]);
        var recorder = new InMemoryUsageRecorder();
        recorder.Record(new TokenUsageRecord(
            RequestId: Guid.NewGuid(),
            ExecutionId: executionId,
            AssignmentId: assignment.AssignmentId,
            AgentName: assignment.AgentKey,
            Provider: providerSentinel,
            RequestedModel: requestedModelSentinel,
            ActualModel: actualModelSentinel,
            InputTokens: 11,
            OutputTokens: 12,
            TotalTokens: 23,
            CachedInputTokens: 2,
            StartedAt: InitialTime,
            CompletedAt: InitialTime.AddSeconds(1),
            Duration: TimeSpan.FromSeconds(1),
            Status: UsageExecutionStatus.Completed,
            ErrorType: errorSentinel,
            IsStreaming: true,
            RequestedProcessingTier: tierSentinel,
            ActualProcessingTier: tierSentinel,
            ProviderRequestId: providerRequestSentinel,
            ProviderCompletionId: providerCompletionSentinel,
            ReasoningTokens: 3,
            CacheWriteTokens: 4,
            EmployeeIdentity: assignment.EmployeeId,
            PricingRegion: regionSentinel,
            Currency: currencySentinel,
            OrganizationIdentity: "synthetic-organization")
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [retentionSentinel] = new(5, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.NativeSdk)
            }
        });
        var reader = new ExecutionAuditReader(store, recorder);

        var earlierReport = Assert.IsType<ExecutionAuditReport>(reader.Get(executionId));
        store.StartAssignment(executionId, assignment.AssignmentId);
        store.FinishAssignment(executionId, assignment.AssignmentId, WorkAssignmentStatus.Completed);
        store.Transition(executionId, ExecutionLifecycleStatus.Completed,
            ExecutionLifecycleReason.AdvisoryCompleted);
        var report = Assert.IsType<ExecutionAuditReport>(reader.Get(executionId));
        var serialized = JsonSerializer.Serialize(report);

        foreach (var sentinel in new[]
        {
            objectiveSentinel,
            titleSentinel,
            assignmentObjectiveSentinel,
            criteriaSentinel,
            constraintSentinel,
            providerSentinel,
            requestedModelSentinel,
            actualModelSentinel,
            tierSentinel,
            providerRequestSentinel,
            providerCompletionSentinel,
            errorSentinel,
            regionSentinel,
            currencySentinel,
            retentionSentinel
        })
        {
            Assert.DoesNotContain(sentinel, serialized, StringComparison.Ordinal);
        }

        using var document = JsonDocument.Parse(serialized);
        var root = document.RootElement;
        Assert.Equal(
            new[] { "Events", "ExecutionId", "UsageReferences" },
            root.EnumerateObject().Select(property => property.Name).OrderBy(name => name));
        Assert.Equal("authorized-principal",
            root.GetProperty("Events")[0].GetProperty("InitiatingPrincipal").GetString());
        Assert.Equal(
            new[]
            {
                "Assignments", "ChangedAssignmentId", "Escalations", "ExecutionId",
                "InitiatingPrincipal", "IsAccepted", "Kind", "LifecycleReason",
                "LifecycleStatus", "OccurredAtUtc", "OrganizationId", "PlanRecorded",
                "Purpose", "Sequence", "WorkItemId"
            },
            root.GetProperty("Events")[0].EnumerateObject()
                .Select(property => property.Name).OrderBy(name => name));
        Assert.Equal(
            new[]
            {
                "AssignmentId", "AssignedByEmployeeId", "EmployeeId", "Sequence", "Status"
            }.OrderBy(name => name, StringComparer.Ordinal),
            root.GetProperty("Events")[1]
                .GetProperty("Assignments")[0]
                .EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(
            new[]
            {
                "AssignmentId", "CompletedAt", "CorrelationStatus", "EmployeeIdentity",
                "ExecutionId", "RequestId", "StartedAt", "Status"
            },
            root.GetProperty("UsageReferences")[0].EnumerateObject()
                .Select(property => property.Name).OrderBy(name => name));
        Assert.Equal(2, earlierReport.Events.Length);
        Assert.Equal(WorkAssignmentStatus.Planned,
            Assert.Single(earlierReport.Events[^1].Assignments).Status);
        Assert.Equal(5, report.Events.Length);
        Assert.Equal(WorkAssignmentStatus.Planned,
            Assert.Single(earlierReport.Events[^1].Assignments).Status);
    }

    private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;
    }
}
