using System.Collections.Immutable;
using AgentEvaluationTests.Infrastructure;
using Organization.Application.Interfaces.Assessment;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;

namespace AgentEvaluationTests.Security;

public sealed class IndependentQaServiceTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private const string Operator = "synthetic-operator";

    [Fact]
    public async Task ActiveQaWithTrustedDelegationCanValidateAndRetainEvidence()
    {
        var fixture = new Fixture();
        var evidence = await fixture.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken);

        Assert.Equal(fixture.QaAssignmentId, evidence.QaAssignmentId);
        Assert.Equal("synthetic-employee-qa", evidence.QaEmployeeId);
        Assert.Equal(fixture.Scope.QaWorkspaceId, evidence.QaWorkspaceId);
        Assert.Equal(0, evidence.ValidationExitCode);
        Assert.Equal(evidence, fixture.Service.GetVerifiedEvidence(
            fixture.ExecutionId, fixture.QaAssignmentId));
        Assert.Equal(evidence, fixture.Service.FindRecord(
            fixture.ExecutionId, fixture.QaAssignmentId)!.Evidence);
        Assert.Equal(1, fixture.Terminal.Calls);
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("inactive")]
    [InlineData("missing-capability")]
    public async Task UnauthorizedOrUntrustedQaRolesAreDenied(string variant)
    {
        var fixture = variant is "inactive" or "missing-capability"
            ? Fixture.WithQaDirectoryVariant(variant)
            : new Fixture(role: variant);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));
        Assert.Equal(0, fixture.Terminal.Calls);
        Assert.Null(fixture.Service.FindRecord(fixture.ExecutionId, fixture.QaAssignmentId));
    }

    [Theory]
    [InlineData("wrong-execution")]
    [InlineData("wrong-assignment")]
    [InlineData("wrong-resource")]
    [InlineData("wrong-organization")]
    [InlineData("untrusted-origin")]
    [InlineData("false-arguments")]
    public async Task ExecutionAssignmentResourceAndArgumentBindingAreExact(string variant)
    {
        var fixture = new Fixture();
        var snapshot = fixture.Context.Snapshot;
        var changed = variant switch
        {
            "wrong-execution" => snapshot with { Scope = snapshot.Scope with
            { Correlation = new UsageExecutionContextSnapshot(Id(9, 9), snapshot.AssignmentId!.Value) } },
            "wrong-assignment" => snapshot with { Scope = snapshot.Scope with
            { Correlation = new UsageExecutionContextSnapshot(fixture.ExecutionId, Id(9, 10)) } },
            "wrong-resource" => snapshot with { EmployeeId = "wrong-resource-owner" },
            "wrong-organization" => snapshot with { OrganizationId = "wrong-organization" },
            "untrusted-origin" => snapshot with { Scope = snapshot.Scope with
            { Origin = new AdvisoryExecutionOrigin("other-principal", AdvisoryExecutionPurpose.Delegation) } },
            _ => snapshot
        };
        fixture.Context.Snapshot = changed;

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.ValidateAsync(
            variant != "false-arguments", TestContext.Current.CancellationToken));
        Assert.Equal(0, fixture.Terminal.Calls);
    }

    [Fact]
    public async Task MissingApprovedScopeFileTerminalOrCandidateDeniesConfiguration()
    {
        var scopeOnly = new Fixture(includeScope: false, approvedFile: null, terminal: null);
        Assert.False(scopeOnly.Service.IsConfigured);
        Assert.Throws<InvalidOperationException>(() => scopeOnly.Service.ReadCandidate(
            true, TestContext.Current.CancellationToken));

        var missingFile = new Fixture(includeFile: false);
        Assert.False(missingFile.Service.IsConfigured);
        await Assert.ThrowsAsync<InvalidOperationException>(() => missingFile.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));

        var missingTerminal = new Fixture(includeTerminal: false);
        Assert.False(missingTerminal.Service.IsConfigured);
        await Assert.ThrowsAsync<InvalidOperationException>(() => missingTerminal.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));

        var missingCandidate = new Fixture(includeCandidate: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => missingCandidate.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("wrong-candidate-assignment")]
    [InlineData("wrong-candidate-execution")]
    [InlineData("wrong-candidate-employee")]
    [InlineData("tampered-candidate")]
    [InlineData("wrong-qa-order")]
    [InlineData("incomplete-engineer")]
    public async Task CandidateAndAssignmentIntegrityBindingsAreVerified(string variant)
    {
        var fixture = variant switch
        {
            "wrong-qa-order" => new Fixture(qaBeforeEngineer: true),
            "incomplete-engineer" => new Fixture(engineerIncomplete: true),
            _ => new Fixture()
        };
        if (variant == "tampered-candidate")
        {
            fixture.ReplaceCandidate(fixture.Candidate with
            {
                Data = fixture.Candidate.Data with { CandidateContent = "tampered synthetic content" }
            });
        }
        else if (variant == "wrong-candidate-assignment")
        {
            fixture.ReplaceCandidate(fixture.Candidate with
            { Data = fixture.Candidate.Data with { AssignmentId = Id(8, 8) } });
        }
        else if (variant == "wrong-candidate-execution")
        {
            fixture.ReplaceCandidate(fixture.Candidate with
            { Data = fixture.Candidate.Data with { ExecutionId = Id(8, 9) } });
        }
        else if (variant == "wrong-candidate-employee")
        {
            fixture.ReplaceCandidate(fixture.Candidate with
            { Data = fixture.Candidate.Data with { EmployeeId = "wrong-engineer" } });
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));
        Assert.Equal(0, fixture.Terminal.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(255)]
    [InlineData(-1)]
    [InlineData(256)]
    public async Task ValidationResultIsPassedToEvidenceAndRejectedWhenInvalid(int exitCode)
    {
        var fixture = new Fixture(exitCode: exitCode);

        if (exitCode is < 0 or > 255)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.ValidateAsync(
                true, TestContext.Current.CancellationToken));
            Assert.Null(fixture.Service.FindRecord(fixture.ExecutionId, fixture.QaAssignmentId));
        }
        else
        {
            var evidence = await fixture.Service.ValidateAsync(
                true, TestContext.Current.CancellationToken);
            Assert.Equal(exitCode, evidence.ValidationExitCode);
        }
    }

    [Fact]
    public async Task EvidenceIsBoundedExecutionAndAssignmentSpecificAndNoSubstitution()
    {
        var fixture = new Fixture();
        await fixture.Service.ValidateAsync(true, TestContext.Current.CancellationToken);

        Assert.NotNull(fixture.Service.GetVerifiedEvidence(fixture.ExecutionId, fixture.QaAssignmentId));
        Assert.Null(fixture.Service.GetVerifiedEvidence(Id(7, 1), fixture.QaAssignmentId));
        Assert.Null(fixture.Service.GetVerifiedEvidence(fixture.ExecutionId, Id(7, 2)));

        var retentionLimit = typeof(IndependentQaService).GetField("MaximumRecords",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(retentionLimit);
        Assert.Equal(32, retentionLimit!.GetRawConstantValue());
        Assert.True(fixture.Service.FindRecord(fixture.ExecutionId, fixture.QaAssignmentId) is not null);
    }

    [Fact]
    public async Task DuplicateConcurrentAndCanceledValidationDenied()
    {
        var fixture = new Fixture();
        var first = fixture.Service.ValidateAsync(true, TestContext.Current.CancellationToken);
        var second = fixture.Service.ValidateAsync(true, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        await first;
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.ValidateAsync(
            true, cancelled.Token));
    }

    [Fact]
    public async Task AuthorizationLossAndAuditFailurePreventEvidencePublication()
    {
        var lostFixture = new Fixture(authorityChanging: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lostFixture.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));
        Assert.Null(lostFixture.Service.FindRecord(lostFixture.ExecutionId, lostFixture.QaAssignmentId));

        var auditFixture = new Fixture(journal: new FailingJournal(6));
        await Assert.ThrowsAsync<InvalidOperationException>(() => auditFixture.Service.ValidateAsync(
            true, TestContext.Current.CancellationToken));
        Assert.Null(auditFixture.Service.FindRecord(auditFixture.ExecutionId, auditFixture.QaAssignmentId));
    }

    [Fact]
    public async Task QaServiceDoesNotAcceptOrReleaseWorkAutonomously()
    {
        var fixture = new Fixture();
        var evidence = await fixture.Service.ValidateAsync(true, TestContext.Current.CancellationToken);

        Assert.Equal(0, evidence.ValidationExitCode);
        Assert.Null(fixture.Service.GetVerifiedEvidence(Id(8, 8), fixture.QaAssignmentId));
        Assert.DoesNotContain(fixture.Store.GetWorkItem(fixture.ExecutionId)!.Work.Assignments,
            assignment => assignment.Status == WorkAssignmentStatus.Completed &&
                          assignment.AssignmentId == fixture.QaAssignmentId);
    }

    private static Guid Id(int kind, int value) =>
        Guid.Parse($"{kind:D8}-0000-0000-0000-{value:D12}");

    private sealed class Fixture
    {
        internal PilotResourceScope Scope { get; }
        internal EmployeeDirectory Directory { get; }
        internal InMemoryExecutionLifecycleStore Store { get; }
        internal MutableContext Context { get; }
        internal RecordingJournal Journal { get; }
        internal SyntheticTerminal Terminal { get; }
        internal EngineeringWorkspaceService Engineering { get; private set; } = null!;
        internal IndependentQaService Service { get; }
        internal EngineeringCandidate Candidate { get; }
        internal Guid ExecutionId { get; } = Id(1, 1);
        internal Guid EngineerAssignmentId { get; } = Id(2, 1);
        internal Guid QaAssignmentId { get; } = Id(2, 2);

        internal Fixture(
            string role = "QAEngineer",
            PilotResourceScope? approvedScope = null,
            ApprovedEngineeringFile? approvedFile = null,
            ICandidateValidationTerminal? terminal = null,
            bool includeFile = true,
            bool includeTerminal = true,
            bool includeCandidate = true,
            bool includeScope = true,
            bool qaBeforeEngineer = false,
            bool engineerIncomplete = false,
            int exitCode = 0,
            bool authorityChanging = false,
            RecordingJournal? journal = null,
            EmployeeDirectory? directory = null)
        {
            Directory = directory ?? new SyntheticEmployeeDirectoryStore().Load();
            Scope = approvedScope ?? new PilotResourceScope(
                OrganizationId, "synthetic-site", "synthetic-repository", Revision,
                "synthetic-engineering-workspace", "synthetic-qa-workspace");
            Store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
            Journal = journal ?? new RecordingJournal();
            Context = new MutableContext();

            var cto = Directory.RequireActive("CTO");
            var engineer = Directory.RequireActive("SoftwareEngineer");
            var employee = Directory.Employees.Single(item => item.AgentKey == role);
            var assigner = role == "CTO" ? Directory.RequireActive("SRE") : cto;
            var origin = new AdvisoryExecutionOrigin(Operator, AdvisoryExecutionPurpose.Delegation);
            Store.Start(ExecutionId, AdvisoryExecutionPurpose.Delegation,
                new WorkItemSeed(OrganizationId, "Synthetic QA work") { ResourceScope = Scope }, origin);

            var assignments = ImmutableArray.Create(
                new WorkAssignment(EngineerAssignmentId, qaBeforeEngineer ? 2 : 1, cto.Id, engineer.Id,
                    "SoftwareEngineer", "Synthetic engineering", "Create candidate",
                    ["criterion-engineering"], [], WorkAssignmentStatus.Planned),
                new WorkAssignment(QaAssignmentId, qaBeforeEngineer ? 1 : 2, assigner.Id, employee.Id,
                    role, "Synthetic QA", "Independent validation",
                    ["criterion-qa"], [], WorkAssignmentStatus.Planned));
            Store.RecordPlan(ExecutionId, assignments);
            if (qaBeforeEngineer)
            {
                Store.StartAssignment(ExecutionId, QaAssignmentId);
            }
            else
            {
                Store.StartAssignment(ExecutionId, EngineerAssignmentId);
            }

            Context.Snapshot = new EmployeeExecutionSnapshot(
                OrganizationId, employee.Id, role,
                new ExecutionScopeSnapshot(new UsageExecutionContextSnapshot(ExecutionId, QaAssignmentId), origin));

            var file = approvedFile ?? new ApprovedEngineeringFile(Scope,
                "src/Synthetic.cs", "class S { string X = \"old\"; }\n",
                EngineeringCandidatePolicy.HashText("class S { string X = \"old\"; }\n"));
            var engineeringContext = new FixedContext(new EmployeeExecutionSnapshot(
                OrganizationId, engineer.Id, "SoftwareEngineer",
                new ExecutionScopeSnapshot(new UsageExecutionContextSnapshot(ExecutionId, EngineerAssignmentId), origin)));
            Engineering = new EngineeringWorkspaceService(
                engineeringContext,
                new ResourceAuthorization(Directory, Store, new ApprovedPilotResources(Scope)),
                Directory, new ApprovedPilotResources(Scope), Journal, TimeProvider.System,
                Operator, includeFile ? file : null);

            Candidate = includeCandidate && includeFile && !qaBeforeEngineer
                ? Engineering.Apply(
                    new EngineeringReplacement(file.ContentSha256, "old", "new"),
                    CancellationToken.None)
                : EngineeringCandidatePolicy.Create(
                    file,
                    new EngineeringReplacement(file.ContentSha256, "old", "new"),
                    Id(9, 1), ExecutionId, EngineerAssignmentId,
                    engineer.Id);

            if (includeCandidate && includeFile && qaBeforeEngineer)
            {
                var candidatesField = typeof(EngineeringWorkspaceService).GetField("_candidates",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var candidates = Assert.IsAssignableFrom<Dictionary<Guid, EngineeringCandidate>>(
                    candidatesField!.GetValue(Engineering));
                candidates.Add(ExecutionId, Candidate);
            }

            if (!qaBeforeEngineer && !engineerIncomplete)
            {
                Store.FinishAssignment(ExecutionId, EngineerAssignmentId,
                    WorkAssignmentStatus.Completed);
                Store.StartAssignment(ExecutionId, QaAssignmentId);
            }
            else if (qaBeforeEngineer)
            {
                SetAssignmentStatus(EngineerAssignmentId, WorkAssignmentStatus.Completed);
                SetAssignmentStatus(QaAssignmentId, WorkAssignmentStatus.Running);
            }
            else
            {
                SetAssignmentStatus(QaAssignmentId, WorkAssignmentStatus.Running);
            }

            Terminal = includeTerminal
                ? new SyntheticTerminal(exitCode, Candidate, GetCriteria())
                : null!;

            var actualTerminal = includeTerminal ? (ICandidateValidationTerminal?)Terminal : terminal;
            var approvedPilot = new ApprovedPilotResources(includeScope ? approvedScope ?? Scope : null);
            var resourceAuthorization = new ResourceAuthorization(Directory, Store, approvedPilot);
            var workspaceAuthorization = new WorkspaceExecutionAuthorization(resourceAuthorization, Directory);
            Service = new IndependentQaService(
                authorityChanging ? new ChangingContext(Context.Snapshot) : Context,
                Store, Directory, approvedPilot, resourceAuthorization, workspaceAuthorization,
                Engineering, Journal, TimeProvider.System, Operator,
                includeFile ? file : null,
                actualTerminal);

            if (!includeCandidate)
            {
                // The engineering service correctly has no matching candidate under this execution.
            }
        }

        internal EngineeringCandidate ReplaceCandidate(EngineeringCandidate candidate)
        {
            var field = typeof(EngineeringWorkspaceService).GetField("_candidates",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var dictionary = Assert.IsAssignableFrom<Dictionary<Guid, EngineeringCandidate>>(
                field!.GetValue(Engineering));
            dictionary[ExecutionId] = candidate;
            return candidate;
        }

        private void SetAssignmentStatus(Guid assignmentId, WorkAssignmentStatus status)
        {
            var workItem = Store.GetWorkItem(ExecutionId)!.Work;
            var assignments = workItem.Assignments
                .Select(assignment => assignment.AssignmentId == assignmentId
                    ? assignment with { Status = status }
                    : assignment)
                .ToImmutableArray();
            typeof(WorkItem).GetProperty(nameof(WorkItem.Assignments))!
                .SetValue(workItem, assignments);
        }

        internal ImmutableArray<CriterionEvidence> GetCriteria() => Store.GetWorkItem(ExecutionId)!.Work.Assignments
            .SelectMany(assignment => assignment.AcceptanceCriteria.Select((text, index) =>
                new CriterionEvidence(assignment.AssignmentId, index, text,
                    CriterionVerificationOutcome.Unverified)))
            .ToImmutableArray();

        internal static Fixture WithQaDirectoryVariant(string variant)
        {
            var baseline = new SyntheticEmployeeDirectoryStore().Load();
            var qa = baseline.RequireActive("QAEngineer");
            var replacement = new Employee(qa.Id, qa.Role,
                variant != "inactive",
                variant == "missing-capability"
                    ? qa.ConfiguredCapabilities.Where(item => item != EmployeeCapability.RunIndependentValidationChecks)
                    : qa.ConfiguredCapabilities);
            var directory = new EmployeeDirectory(baseline.OrganizationId,
                baseline.Employees.Select(item => item.AgentKey == "QAEngineer" ? replacement : item));
            return new Fixture(directory: directory);
        }
    }

    private sealed class SyntheticTerminal(int exitCode, EngineeringCandidate candidate,
        ImmutableArray<CriterionEvidence> criteria) : ICandidateValidationTerminal
    {
        internal int Calls { get; private set; }

        public async Task<CandidateValidationReport> ExecuteAsync(
            CandidateValidationPlan plan,
            CancellationToken cancellationToken)
        {
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(candidate, plan.Candidate);
            Assert.Equal(criteria, plan.RequiredCriteria);
            await Task.Yield();
            return new CandidateValidationReport(
                new string('3', 64),
                candidate.EvidenceSha256,
                candidate.Data.AfterSha256,
                exitCode,
                "deterministic synthetic validation output",
                criteria);
        }
    }

    private sealed class MutableContext : IEmployeeExecutionContext
    {
        internal EmployeeExecutionSnapshot Snapshot { get; set; } = null!;
        public EmployeeExecutionSnapshot Capture() => Snapshot;
    }

    private sealed class FixedContext(EmployeeExecutionSnapshot snapshot) : IEmployeeExecutionContext
    {
        public EmployeeExecutionSnapshot Capture() => snapshot;
    }

    private sealed class ChangingContext(EmployeeExecutionSnapshot original) : IEmployeeExecutionContext
    {
        private int calls;
        public EmployeeExecutionSnapshot Capture() => Interlocked.Increment(ref calls) == 1
            ? original
            : original with
            {
                Scope = original.Scope with
                {
                    Correlation = new UsageExecutionContextSnapshot(Id(6, 6), original.AssignmentId!.Value)
                }
            };
    }

    private class RecordingJournal : IToolAuditJournal
    {
        private readonly List<ToolAuditEntry> _entries = [];

        public virtual void Append(ToolAuditEntry entry) => _entries.Add(entry);

        public IReadOnlyList<ToolAuditEntry> GetEntries() => _entries.ToArray();
    }

    private sealed class FailingJournal(int failOnAppend) : RecordingJournal
    {
        public override void Append(ToolAuditEntry entry)
        {
            if (GetEntries().Count + 1 == failOnAppend)
            {
                throw new InvalidOperationException("synthetic audit failure");
            }

            base.Append(entry);
        }
    }
}
