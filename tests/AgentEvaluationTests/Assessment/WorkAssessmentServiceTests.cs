using System.Collections.Immutable;
using AgentEvaluationTests.Infrastructure;
using Organization.Application.Interfaces.Assessment;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Assessment;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Organization.Infrastructure.Security;
using Moq;

namespace AgentEvaluationTests.Assessment;

public sealed class WorkAssessmentServiceTests
{
    private const string OperatorSubject = "synthetic-trusted-operator";
    private const string BaseRevision = "0123456789abcdef0123456789abcdef01234567";
    private const string CandidateRevision = "abcdef0123456789abcdef0123456789abcdef01";
    private const string Digest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly DateTimeOffset EvidenceTime =
        new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static Guid SyntheticGuid(int suffix) =>
        Guid.Parse($"00000000-0000-0000-0000-{suffix:D12}");

    private static PilotResourceScope CreateScope(
        string organizationId = "synthetic-organization",
        string repositoryId = "synthetic-repository",
        string revision = BaseRevision) =>
        new(
            organizationId,
            "synthetic-website",
            repositoryId,
            revision,
            "synthetic-engineer-workspace",
            "synthetic-qa-workspace");

    private static HumanApprovalTarget CreateTarget(Guid executionId) =>
        new(
            HumanApprovalTarget.ReleaseHandoffAction,
            "synthetic-organization",
            executionId,
            "synthetic-repository",
            BaseRevision,
            CandidateRevision,
            Digest);

    private static Fixture CreateFixture(
        IReadOnlyList<AssignmentSpec>? specs = null,
        EmployeeDirectory? directory = null,
        PilotResourceScope? workScope = null,
        string? principal = OperatorSubject,
        bool complete = true)
    {
        directory ??= new SyntheticEmployeeDirectoryStore().Load();
        var scope = CreateScope();
        var cto = directory.Employees.Single(employee =>
            employee.Role == EmployeeRole.CTO);
        var defaultSpecs = new AssignmentSpec[]
        {
            new("SoftwareEngineer", "synthetic-employee-software"),
            new("QAEngineer", "synthetic-employee-qa")
        };
        specs ??= defaultSpecs;
        var assignments = specs
            .Select((spec, index) => new WorkAssignment(
                SyntheticGuid(index + 1),
                index + 1,
                spec.AssignedByEmployeeId ?? cto.Id,
                spec.EmployeeId,
                spec.AgentKey,
                $"Synthetic {spec.AgentKey} assignment",
                "Perform bounded synthetic work",
                [$"criterion-{index + 1}"],
                [],
                WorkAssignmentStatus.Planned))
            .ToImmutableArray();

        var executionId = SyntheticGuid(100);
        var store = new InMemoryExecutionLifecycleStore(new FixedTimeProvider());
        var origin = principal is null
            ? null
            : new AdvisoryExecutionOrigin(principal, AdvisoryExecutionPurpose.Delegation);
        store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed("synthetic-organization", "Synthetic assessment work")
            {
                ResourceScope = workScope ?? scope
            },
            origin);
        store.RecordPlan(executionId, assignments);

        if (complete)
        {
            foreach (var assignment in assignments)
            {
                store.StartAssignment(executionId, assignment.AssignmentId);
                store.FinishAssignment(
                    executionId,
                    assignment.AssignmentId,
                    WorkAssignmentStatus.Completed);
            }

            store.Transition(
                executionId,
                ExecutionLifecycleStatus.Completed,
                ExecutionLifecycleReason.AdvisoryCompleted);
        }

        var completedAssignments = assignments.Select(assignment =>
            assignment with { Status = WorkAssignmentStatus.Completed });
        var finalQa = assignments.LastOrDefault(assignment =>
            assignment.AgentKey == "QAEngineer");
        var validationInvocationId = SyntheticGuid(200);
        var qaEvidence = new IndependentQaEvidence(
            CreateTarget(executionId),
            finalQa?.AssignmentId ?? SyntheticGuid(201),
            "synthetic-employee-qa",
            scope.QaWorkspaceId,
            validationInvocationId,
            0,
            completedAssignments
                .SelectMany(assignment => assignment.AcceptanceCriteria
                    .Select((criterion, index) => new CriterionEvidence(
                        assignment.AssignmentId,
                        index,
                        criterion,
                        CriterionVerificationOutcome.Passed)))
                .ToImmutableArray());

        var auditJournal = CreateAuditJournal(
            qaEvidence,
            "synthetic-organization",
            "synthetic-employee-qa",
            "QAEngineer",
            executionId,
            qaEvidence.QaAssignmentId,
            scope.QaWorkspaceId);

        return new Fixture(
            executionId,
            scope,
            CreateTarget(executionId),
            directory,
            assignments,
            store,
            store,
            qaEvidence,
            auditJournal,
            auditJournal);
    }

    private static InMemoryToolAuditJournal CreateAuditJournal(
        IndependentQaEvidence evidence,
        string organizationId,
        string employeeId,
        string agentKey,
        Guid executionId,
        Guid assignmentId,
        string workspaceId,
        bool includeCompletion = true)
    {
        var journal = new InMemoryToolAuditJournal();
        var authorized = new ToolAuditEntry(
            evidence.ValidationInvocationId,
            EvidenceTime,
            organizationId,
            employeeId,
            agentKey,
            executionId,
            assignmentId,
            WorkspaceCheckOperation.RunIndependentValidation.ToString(),
            workspaceId,
            ToolAuditOutcome.Authorized,
            "WorkspacePolicyAllowed",
            WorkspaceExecutionAuthorization.PolicyVersion);
        journal.Append(authorized);

        if (includeCompletion)
        {
            journal.Append(authorized with
            {
                OccurredAtUtc = EvidenceTime.AddSeconds(1),
                Outcome = ToolAuditOutcome.Completed,
                Reason = "WorkspaceCheckCompleted"
            });
        }

        return journal;
    }

    private static EmployeeDirectory CreateDirectory(
        EmployeeRole changedRole,
        bool active,
        bool retainRequiredCapability)
    {
        var employees = new SyntheticEmployeeDirectoryStore()
            .Load()
            .Employees
            .Select(employee =>
            {
                if (employee.Role != changedRole)
                {
                    return employee;
                }

                var capability = changedRole == EmployeeRole.CTO
                    ? EmployeeCapability.AssessReleaseReadiness
                    : EmployeeCapability.RecordValidationEvidence;
                var capabilities = SyntheticEmployeeDirectoryStore
                    .CapabilitiesFor(changedRole)
                    .Where(item => retainRequiredCapability || item != capability);
                return new Employee(
                    employee.Id,
                    employee.Role,
                    active,
                    capabilities);
            });

        return new EmployeeDirectory("synthetic-organization", employees);
    }

    private static WorkAssessmentService CreateService(
        Fixture fixture,
        IExecutionLifecycleStore? lifecycleStore = null,
        ApprovedPilotResources? approvedResources = null,
        EmployeeDirectory? directory = null,
        IToolAuditEvidenceReader? auditReader = null,
        IIndependentQaEvidenceReader? qaReader = null,
        bool useDefaultQaReader = true)
    {
        return new WorkAssessmentService(
            directory ?? fixture.Directory,
            lifecycleStore ?? fixture.LifecycleStore,
            approvedResources ?? new ApprovedPilotResources(fixture.Scope),
            auditReader ?? fixture.AuditReader,
            OperatorSubject,
            qaReader ?? (useDefaultQaReader
                ? new StaticQaEvidenceReader(fixture.QaEvidence)
                : null));
    }

    private static WorkAssessmentResult AssessAndAssertUnchanged(
        Fixture fixture,
        WorkAssessmentService service,
        HumanApprovalTarget? target)
    {
        var before = Assert.IsType<WorkItemSnapshot>(
            fixture.LifecycleStore.GetWorkItem(fixture.ExecutionId));
        var result = service.Assess(target);
        var after = Assert.IsType<WorkItemSnapshot>(
            fixture.LifecycleStore.GetWorkItem(fixture.ExecutionId));

        Assert.Equal(before.Execution.State.ExecutionId,
            after.Execution.State.ExecutionId);
        Assert.Equal(before.Execution.State.Status,
            after.Execution.State.Status);
        Assert.Equal(before.Execution.State.Reason,
            after.Execution.State.Reason);
        Assert.Equal(before.Execution.State.StartedAtUtc,
            after.Execution.State.StartedAtUtc);
        Assert.Equal(before.Execution.State.ChangedAtUtc,
            after.Execution.State.ChangedAtUtc);
        Assert.Equal(before.Execution.Purpose, after.Execution.Purpose);
        Assert.Equal(before.Execution.InitiatingPrincipal,
            after.Execution.InitiatingPrincipal);
        Assert.Equal(before.Work.Id, after.Work.Id);
        Assert.Equal(before.Work.OrganizationId, after.Work.OrganizationId);
        Assert.Equal(before.Work.Objective, after.Work.Objective);
        Assert.Equal(before.Work.ResourceScope, after.Work.ResourceScope);
        Assert.Equal(before.Work.PlanRecorded, after.Work.PlanRecorded);
        Assert.False(before.Work.IsAccepted);
        Assert.False(after.Work.IsAccepted);
        Assert.Equal(before.Work.Assignments.Length,
            after.Work.Assignments.Length);
        for (var index = 0; index < before.Work.Assignments.Length; index++)
        {
            var oldAssignment = before.Work.Assignments[index];
            var newAssignment = after.Work.Assignments[index];
            Assert.Equal(oldAssignment.AssignmentId, newAssignment.AssignmentId);
            Assert.Equal(oldAssignment.Sequence, newAssignment.Sequence);
            Assert.Equal(oldAssignment.AssignedByEmployeeId,
                newAssignment.AssignedByEmployeeId);
            Assert.Equal(oldAssignment.EmployeeId, newAssignment.EmployeeId);
            Assert.Equal(oldAssignment.AgentKey, newAssignment.AgentKey);
            Assert.Equal(oldAssignment.Title, newAssignment.Title);
            Assert.Equal(oldAssignment.Objective, newAssignment.Objective);
            Assert.Equal(oldAssignment.AcceptanceCriteria.ToArray(),
                newAssignment.AcceptanceCriteria.ToArray());
            Assert.Equal(oldAssignment.Constraints.ToArray(),
                newAssignment.Constraints.ToArray());
            Assert.Equal(oldAssignment.Status, newAssignment.Status);
        }

        Assert.Equal(before.Work.Escalations.Length,
            after.Work.Escalations.Length);
        Assert.Equal(before.Work.Escalations.Select(item => item.AssignmentId),
            after.Work.Escalations.Select(item => item.AssignmentId));
        Assert.Equal(before.Work.Escalations.Select(item => item.RelatedEmployeeId),
            after.Work.Escalations.Select(item => item.RelatedEmployeeId));
        return result;
    }

    private static void AssertDisposition(
        WorkAssessmentResult result,
        WorkAssessmentDisposition disposition,
        string reason)
    {
        Assert.Equal(disposition, result.Disposition);
        Assert.Equal(reason, result.Reason);
        Assert.Equal(WorkAssessmentService.PolicyVersion, result.PolicyVersion);
    }

    private static WorkAssessmentResult Assess(
        Fixture fixture,
        HumanApprovalTarget? target = null,
        IExecutionLifecycleStore? lifecycleStore = null,
        ApprovedPilotResources? approvedResources = null,
        EmployeeDirectory? directory = null,
        IToolAuditEvidenceReader? auditReader = null,
        IIndependentQaEvidenceReader? qaReader = null,
        bool useDefaultQaReader = true,
        bool useFixtureTarget = true)
    {
        var selectedLifecycle = lifecycleStore ?? fixture.LifecycleStore;
        fixture.LifecycleStore = selectedLifecycle;
        var service = CreateService(
            fixture,
            lifecycleStore: selectedLifecycle,
            approvedResources: approvedResources,
            directory: directory,
            auditReader: auditReader,
            qaReader: qaReader,
            useDefaultQaReader: useDefaultQaReader);
        return AssessAndAssertUnchanged(
            fixture,
            service,
            useFixtureTarget ? target ?? fixture.Target : target);
    }

    private static IExecutionLifecycleStore CompletedSnapshotStore(
        Fixture fixture,
        WorkItem work,
        AdvisoryExecutionPurpose purpose = AdvisoryExecutionPurpose.Delegation)
    {
        var started = ExecutionLifecycle.Start(
            fixture.ExecutionId,
            EvidenceTime);
        var completed = started.Transition(
            ExecutionLifecycleStatus.Completed,
            ExecutionLifecycleReason.AdvisoryCompleted,
            EvidenceTime.AddSeconds(1));
        var snapshot = new WorkItemSnapshot(
            new ExecutionLifecycleRecord(
                completed,
                purpose,
                OperatorSubject),
            work);
        var store = new Mock<IExecutionLifecycleStore>(MockBehavior.Strict);
        store.Setup(item => item.GetWorkItem(fixture.ExecutionId))
            .Returns(snapshot);
        return store.Object;
    }

    [Fact]
    public void CompletedExecutionAndAssignmentsAloneCannotSatisfyAcceptance()
    {
        var fixture = CreateFixture();

        var result = Assess(
            fixture,
            useDefaultQaReader: false);

        Assert.Equal(ExecutionLifecycleStatus.Completed,
            fixture.LifecycleStore.GetWorkItem(fixture.ExecutionId)!.Execution.State.Status);
        Assert.All(fixture.LifecycleStore.GetWorkItem(fixture.ExecutionId)!.Work.Assignments,
            assignment => Assert.Equal(WorkAssignmentStatus.Completed, assignment.Status));
        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "IndependentQaEvidenceReaderUnavailable");
    }

    [Fact]
    public void NullAssessmentTargetIsRejected()
    {
        var fixture = CreateFixture();
        var result = Assess(
            fixture,
            target: null,
            useFixtureTarget: false);
        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "InvalidAssessmentTarget");
    }

    [Theory]
    [InlineData("action")]
    [InlineData("digest")]
    [InlineData("base-revision")]
    public void InvalidAssessmentTargetIsRejected(string invalidField)
    {
        var fixture = CreateFixture();
        var target = invalidField switch
        {
            "action" => fixture.Target with { Action = "OtherAction" },
            "digest" => fixture.Target with { EvidenceSha256 = "not-a-sha256" },
            "base-revision" => fixture.Target with { BaseRevision = "main" },
            _ => throw new ArgumentOutOfRangeException(nameof(invalidField))
        };

        var result = Assess(fixture, target);

        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "InvalidAssessmentTarget");
    }

    [Fact]
    public void MissingApprovedScopeBlocksAssessment()
    {
        var fixture = CreateFixture();
        var result = Assess(
            fixture,
            approvedResources: new ApprovedPilotResources(null));
        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "AssessmentResourceAuthorityUnavailable");
    }

    [Theory]
    [InlineData("missing-execution")]
    [InlineData("running")]
    [InlineData("wrong-purpose")]
    [InlineData("untrusted-principal")]
    public void MissingOrUntrustedCompletedWorkBlocksAssessment(string condition)
    {
        var fixture = condition switch
        {
            "running" => CreateFixture(complete: false),
            "untrusted-principal" => CreateFixture(principal: "another-operator"),
            _ => CreateFixture()
        };
        var target = condition == "missing-execution"
            ? fixture.Target with { ExecutionId = SyntheticGuid(999) }
            : fixture.Target;
        var lifecycleStore = condition == "wrong-purpose"
            ? CompletedSnapshotStore(
                fixture,
                Assert.IsType<WorkItemSnapshot>(fixture.Store.GetWorkItem(fixture.ExecutionId)).Work,
                AdvisoryExecutionPurpose.IncidentInvestigation)
            : null;

        var result = Assess(fixture, target, lifecycleStore: lifecycleStore);

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "CompletedTrustedWorkRequired");
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("repository")]
    [InlineData("base-revision")]
    public void AssessmentScopeMismatchIsRejected(string mismatch)
    {
        var fixture = CreateFixture();
        var target = mismatch switch
        {
            "organization" => fixture.Target with
            {
                OrganizationId = "another-organization"
            },
            "repository" => fixture.Target with
            {
                RepositoryId = "another-repository"
            },
            "base-revision" => fixture.Target with
            {
                BaseRevision = "1111111111111111111111111111111111111111"
            },
            _ => throw new ArgumentOutOfRangeException(nameof(mismatch))
        };

        var result = Assess(fixture, target);

        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "AssessmentResourceScopeMismatch");
    }

    [Fact]
    public void WorkItemScopeMismatchIsRejected()
    {
        var fixture = CreateFixture(workScope: CreateScope(repositoryId: "another-repository"));
        var result = Assess(fixture);
        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "AssessmentWorkScopeMismatch");
    }

    [Fact]
    public void UnchangedRemediationCandidateIsRejected()
    {
        var fixture = CreateFixture();
        var target = fixture.Target with { CandidateRevision = BaseRevision };
        var result = Assess(fixture, target);
        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "RemediationCandidateUnchanged");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrecordedPlanOrIncompleteAssignmentIsBlocked(bool recordPlan)
    {
        var fixture = CreateFixture();
        WorkItem work = WorkItem.Create(
            fixture.ExecutionId,
            "synthetic-organization",
            "Synthetic incomplete work",
            fixture.Scope);
        if (recordPlan)
        {
            work = work.RecordPlan([fixture.Assignments[0]]);
        }

        var result = Assess(
            fixture,
            lifecycleStore: CompletedSnapshotStore(fixture, work));

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "AssessmentAssignmentsIncomplete");
    }

    [Theory]
    [InlineData(EmployeeRole.CTO, false, true)]
    [InlineData(EmployeeRole.CTO, true, false)]
    [InlineData(EmployeeRole.QAEngineer, false, true)]
    [InlineData(EmployeeRole.QAEngineer, true, false)]
    public void InactiveOrCapabilityIneligibleAuthorityBlocksAssessment(
        EmployeeRole role,
        bool active,
        bool retainRequiredCapability)
    {
        var fixture = CreateFixture();
        var directory = CreateDirectory(role, active, retainRequiredCapability);

        var result = Assess(fixture, directory: directory);

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "AssessmentEmployeeAuthorityUnavailable");
    }

    [Theory]
    [InlineData("assigner")]
    [InlineData("employee")]
    public void IncorrectAssignmentAttributionOrEmployeeBindingIsRejected(
        string mismatch)
    {
        var specs = new AssignmentSpec[]
        {
            new(
                "SoftwareEngineer",
                mismatch == "employee" ? "unbound-software-employee" : "synthetic-employee-software",
                mismatch == "assigner" ? "unbound-cto" : null),
            new("QAEngineer", "synthetic-employee-qa")
        };
        var fixture = CreateFixture(specs);

        var result = Assess(fixture);

        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "AssessmentEmployeeBindingMismatch");
    }

    [Theory]
    [InlineData("engineer")]
    [InlineData("qa")]
    public void MissingFinalEngineeringOrQaAssignmentBlocksAssessment(string missingRole)
    {
        var specs = missingRole == "engineer"
            ? new[] { new AssignmentSpec("QAEngineer", "synthetic-employee-qa") }
            : new[] { new AssignmentSpec("SoftwareEngineer", "synthetic-employee-software") };
        var fixture = CreateFixture(specs);

        var result = Assess(fixture);

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "IndependentFinalQaRequired");
    }

    [Fact]
    public void FinalQaMustFollowFinalEngineer()
    {
        var fixture = CreateFixture(
        [
            new AssignmentSpec("QAEngineer", "synthetic-employee-qa"),
            new AssignmentSpec("SoftwareEngineer", "synthetic-employee-software")
        ]);

        var result = Assess(fixture);

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "IndependentFinalQaRequired");
    }

    [Theory]
    [InlineData("missing", "IndependentQaEvidenceReaderUnavailable")]
    [InlineData("null", "IndependentQaEvidenceMissing")]
    [InlineData("throws", "IndependentQaEvidenceUnavailable")]
    public void MissingNullOrFailingQaReaderBlocksAssessment(
        string readerState,
        string expectedReason)
    {
        var fixture = CreateFixture();
        IIndependentQaEvidenceReader? reader = readerState switch
        {
            "null" => new StaticQaEvidenceReader(null),
            "throws" => new StaticQaEvidenceReader(
                fixture.QaEvidence,
                new InvalidOperationException("synthetic evidence reader failure")),
            _ => null
        };
        var result = Assess(
            fixture,
            qaReader: reader,
            useDefaultQaReader: false);

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            expectedReason);
    }

    [Theory]
    [InlineData("execution")]
    [InlineData("candidate")]
    [InlineData("digest")]
    [InlineData("assignment")]
    [InlineData("employee")]
    [InlineData("workspace")]
    public void QaEvidenceBindingMismatchIsRejected(string mismatch)
    {
        var fixture = CreateFixture();
        var evidence = fixture.QaEvidence;
        evidence = mismatch switch
        {
            "execution" => evidence with
            {
                Target = evidence.Target with { ExecutionId = SyntheticGuid(999) }
            },
            "candidate" => evidence with
            {
                Target = evidence.Target with
                {
                    CandidateRevision = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
                }
            },
            "digest" => evidence with
            {
                Target = evidence.Target with
                {
                    EvidenceSha256 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
                }
            },
            "assignment" => evidence with { QaAssignmentId = SyntheticGuid(999) },
            "employee" => evidence with { QaEmployeeId = "another-qa-employee" },
            "workspace" => evidence with { QaWorkspaceId = "another-qa-workspace" },
            _ => throw new ArgumentOutOfRangeException(nameof(mismatch))
        };
        var result = Assess(
            fixture,
            qaReader: new StaticQaEvidenceReader(evidence));

        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "IndependentQaEvidenceBindingMismatch");
    }

    [Fact]
    public void NonzeroQaValidationExitCodeIsRejected()
    {
        var fixture = CreateFixture();
        var evidence = fixture.QaEvidence with { ValidationExitCode = 17 };
        var result = Assess(
            fixture,
            qaReader: new StaticQaEvidenceReader(evidence));
        AssertDisposition(result, WorkAssessmentDisposition.Rejected,
            "IndependentQaValidationFailed");
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("invalid")]
    [InlineData("mismatched")]
    [InlineData("reader-fails")]
    public void MissingInvalidOrMismatchedAuditEvidenceBlocksAssessment(
        string auditState)
    {
        var fixture = CreateFixture();
        IToolAuditEvidenceReader reader = auditState switch
        {
            "invalid" => new StaticAuditReader(
                Tamper(fixture.AuditJournal.GetEvidence())),
            "mismatched" => CreateAuditJournal(
                fixture.QaEvidence,
                "synthetic-organization",
                "different-employee",
                "QAEngineer",
                fixture.ExecutionId,
                fixture.QaEvidence.QaAssignmentId,
                fixture.Scope.QaWorkspaceId),
            "reader-fails" => new StaticAuditReader(
                fixture.AuditJournal.GetEvidence(),
                new InvalidOperationException("synthetic audit reader failure")),
            _ => new InMemoryToolAuditJournal()
        };

        var result = Assess(fixture, auditReader: reader);

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "IndependentQaAuditUnavailable");
    }

    [Fact]
    public void AuthorizationAuditWithoutSuccessfulCompletionIsInsufficient()
    {
        var fixture = CreateFixture();
        var authorizedOnly = CreateAuditJournal(
            fixture.QaEvidence,
            "synthetic-organization",
            "synthetic-employee-qa",
            "QAEngineer",
            fixture.ExecutionId,
            fixture.QaEvidence.QaAssignmentId,
            fixture.Scope.QaWorkspaceId,
            includeCompletion: false);

        var result = Assess(fixture, auditReader: authorizedOnly);

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "IndependentQaAuditUnavailable");
        Assert.Single(authorizedOnly.GetEntries());
        Assert.Equal(ToolAuditOutcome.Authorized,
            authorizedOnly.GetEntries()[0].Outcome);
    }

    [Fact]
    public void SuccessfulAuditRecordsAloneDoNotSatisfyAcceptanceCriteria()
    {
        var fixture = CreateFixture();
        var evidenceWithoutCriteria = fixture.QaEvidence with
        {
            Criteria = ImmutableArray<CriterionEvidence>.Empty
        };

        var result = Assess(
            fixture,
            qaReader: new StaticQaEvidenceReader(evidenceWithoutCriteria));

        AssertDisposition(result, WorkAssessmentDisposition.Blocked,
            "AcceptanceEvidenceMissing");
        Assert.Equal(2, fixture.AuditJournal.GetEntries().Count);
        Assert.Equal(ToolAuditOutcome.Authorized,
            fixture.AuditJournal.GetEntries()[0].Outcome);
        Assert.Equal(ToolAuditOutcome.Completed,
            fixture.AuditJournal.GetEntries()[1].Outcome);
    }

    [Fact]
    public void IndependentPassingEvidenceAndMatchingSuccessfulAuditSatisfyCriteria()
    {
        var fixture = CreateFixture();

        var result = Assess(fixture);

        AssertDisposition(result, WorkAssessmentDisposition.CriteriaSatisfied,
            "AllAcceptanceCriteriaSatisfied");
        Assert.Equal(fixture.QaEvidence.QaAssignmentId, result.QaAssignmentId);
        Assert.Equal(fixture.QaEvidence.ValidationInvocationId,
            result.ValidationInvocationId);
        Assert.Equal(fixture.Assignments.Length, fixture.QaEvidence.Criteria.Length);
        Assert.Equal(2, fixture.AuditJournal.GetEntries().Count);
        Assert.Equal(ToolAuditOutcome.Authorized,
            fixture.AuditJournal.GetEntries()[0].Outcome);
        Assert.Equal(ToolAuditOutcome.Completed,
            fixture.AuditJournal.GetEntries()[1].Outcome);
        Assert.All(fixture.QaEvidence.Criteria, evidence =>
            Assert.Equal(CriterionVerificationOutcome.Passed, evidence.Outcome));
    }

    private static ToolAuditEvidenceSnapshot Tamper(
        ToolAuditEvidenceSnapshot snapshot)
    {
        var first = snapshot.Entries[0] with
        {
            Hash = new string('f', 64)
        };
        return snapshot with
        {
            Entries = snapshot.Entries.SetItem(0, first)
        };
    }

    private sealed record AssignmentSpec(
        string AgentKey,
        string EmployeeId,
        string? AssignedByEmployeeId = null);

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => EvidenceTime;
    }

    private sealed class Fixture(
        Guid executionId,
        PilotResourceScope scope,
        HumanApprovalTarget target,
        EmployeeDirectory directory,
        ImmutableArray<WorkAssignment> assignments,
        InMemoryExecutionLifecycleStore store,
        IExecutionLifecycleStore lifecycleStore,
        IndependentQaEvidence qaEvidence,
        InMemoryToolAuditJournal auditJournal,
        IToolAuditEvidenceReader auditReader)
    {
        public Guid ExecutionId { get; } = executionId;
        public PilotResourceScope Scope { get; } = scope;
        public HumanApprovalTarget Target { get; } = target;
        public EmployeeDirectory Directory { get; } = directory;
        public ImmutableArray<WorkAssignment> Assignments { get; } = assignments;
        public InMemoryExecutionLifecycleStore Store { get; } = store;
        public IExecutionLifecycleStore LifecycleStore { get; set; } = lifecycleStore;
        public IndependentQaEvidence QaEvidence { get; } = qaEvidence;
        public InMemoryToolAuditJournal AuditJournal { get; } = auditJournal;
        public IToolAuditEvidenceReader AuditReader { get; } = auditReader;
    }

    private sealed class StaticQaEvidenceReader(
        IndependentQaEvidence? evidence,
        Exception? failure = null) : IIndependentQaEvidenceReader
    {
        public IndependentQaEvidence? GetVerifiedEvidence(
            Guid executionId,
            Guid qaAssignmentId)
        {
            if (failure is not null)
            {
                throw failure;
            }

            return evidence;
        }
    }

    private sealed class StaticAuditReader(
        ToolAuditEvidenceSnapshot snapshot,
        Exception? failure = null) : IToolAuditEvidenceReader
    {
        public ToolAuditEvidenceSnapshot GetEvidence()
        {
            if (failure is not null)
            {
                throw failure;
            }

            return snapshot;
        }
    }
}
