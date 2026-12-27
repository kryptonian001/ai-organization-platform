using AgentEvaluationTests.Infrastructure;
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
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;

namespace AgentEvaluationTests.Security;

public sealed class EngineeringWorkspaceServiceTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private const string Source = "class SyntheticSource { const string Marker = \"old\"; }\n";
    private const string Operator = "synthetic-operator";

    private static PilotResourceScope CreateScope(
        string repository = "synthetic-repository",
        string workspace = "synthetic-engineering-workspace") => new(
        OrganizationId,
        "synthetic-site",
        repository,
        Revision,
        workspace,
        "synthetic-qa-workspace");

    private static ApprovedEngineeringFile CreateFile(
        PilotResourceScope? scope = null) => new(
        scope ?? CreateScope(),
        "src/SyntheticSource.cs",
        Source,
        EngineeringCandidatePolicy.HashText(Source));

    private static Guid Id(int kind, int value) =>
        Guid.Parse($"{kind:D8}-0000-0000-0000-{value:D12}");

    [Fact]
    public void TrustedRunningSoftwareEngineerCanReadApprovedSource()
    {
        var fixture = new Fixture();

        var result = fixture.Service.Read(true, TestContext.Current.CancellationToken);

        Assert.Equal(fixture.Scope.RepositoryId, result.RepositoryId);
        Assert.Equal(fixture.Scope.RepositoryRevision, result.BaseRevision);
        Assert.Equal(fixture.File.RelativePath, result.RelativePath);
        Assert.Equal(Source, result.Content);
        Assert.Equal(fixture.File.ContentSha256, result.ContentSha256);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed },
            fixture.Journal.Entries.Select(entry => entry.Outcome));
    }

    [Fact]
    public void ValidCandidateRetainsExactEvidenceAndCorrelatedAudits()
    {
        var fixture = new Fixture();

        var candidate = fixture.Service.Apply(
            new EngineeringReplacement(fixture.File.ContentSha256, "old", "new"),
            TestContext.Current.CancellationToken);

        Assert.Same(candidate, fixture.Service.FindCandidate(fixture.ExecutionId));
        Assert.Equal(fixture.ExecutionId, candidate.Data.ExecutionId);
        Assert.Equal(fixture.AssignmentId, candidate.Data.AssignmentId);
        Assert.Equal("synthetic-employee-software", candidate.Data.EmployeeId);
        Assert.Equal(OrganizationId, candidate.Data.OrganizationId);
        Assert.Equal(fixture.Scope.RepositoryId, candidate.Data.RepositoryId);
        Assert.Equal(fixture.Scope.EngineerWorkspaceId, candidate.Data.WorkspaceId);
        Assert.Equal(fixture.Scope.RepositoryRevision, candidate.Data.BaseRevision);
        Assert.Equal(fixture.File.RelativePath, candidate.Data.RelativePath);
        Assert.Equal(Source, fixture.File.Content);

        var entries = fixture.Journal.Entries;
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed },
            entries.Select(entry => entry.Outcome));
        Assert.Equal(entries[0].InvocationId, entries[1].InvocationId);
        Assert.NotEqual(Guid.Empty, candidate.Data.InvocationId);
        Assert.Equal(candidate.Data.InvocationId, entries[0].InvocationId);
        foreach (var entry in entries)
        {
            Assert.Equal(OrganizationId, entry.OrganizationId);
            Assert.Equal("synthetic-employee-software", entry.EmployeeId);
            Assert.Equal("SoftwareEngineer", entry.AgentKey);
            Assert.Equal(fixture.ExecutionId, entry.ExecutionId);
            Assert.Equal(fixture.AssignmentId, entry.AssignmentId);
            Assert.Equal("ApplyIsolatedRemediation", entry.ToolName);
            Assert.Equal(fixture.Scope.EngineerWorkspaceId, entry.ResourceId);
            Assert.Equal(EngineeringWorkspaceService.PolicyVersion, entry.PolicyVersion);
        }
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("QAEngineer")]
    public void OtherRolesCannotReadOrCreateCandidates(string role)
    {
        var fixture = new Fixture(role);

        Assert.Throws<InvalidOperationException>(() => fixture.Service.Read(
            true, TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => fixture.Service.Apply(
            new EngineeringReplacement(fixture.File.ContentSha256, "old", "new"),
            TestContext.Current.CancellationToken));
        Assert.Null(fixture.Service.FindCandidate(fixture.ExecutionId));
        Assert.All(fixture.Journal.Entries, entry => Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome));
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("missing-capability")]
    public void InactiveOrInsufficientlyCapableEmployeeCannotPublish(string variant)
    {
        var baseline = new SyntheticEmployeeDirectoryStore().Load();
        var software = baseline.Employees.Single(employee => employee.AgentKey == "SoftwareEngineer");
        var replacement = new Employee(
            software.Id,
            software.Role,
            isActive: variant != "inactive",
            configuredCapabilities: variant == "missing-capability"
                ? software.ConfiguredCapabilities.Where(capability =>
                    capability != EmployeeCapability.ApplyIsolatedRemediation)
                : software.ConfiguredCapabilities);
        var directory = new EmployeeDirectory(
            baseline.OrganizationId,
            baseline.Employees.Select(employee => employee.AgentKey == "SoftwareEngineer"
                ? replacement
                : employee));
        var fixture = new Fixture(directory: directory);

        if (variant == "missing-capability")
        {
            var view = fixture.Service.Read(true, TestContext.Current.CancellationToken);
            Assert.Equal(Source, view.Content);
        }

        Assert.Throws<InvalidOperationException>(() => fixture.Service.Apply(
            new EngineeringReplacement(fixture.File.ContentSha256, "old", "new"),
            TestContext.Current.CancellationToken));
        Assert.Null(fixture.Service.FindCandidate(fixture.ExecutionId));
    }

    [Fact]
    public void UntrustedOriginAndMismatchedExecutionOrAssignmentAreDenied()
    {
        var trustedFixture = new Fixture();
        var trustedSnapshot = trustedFixture.Context.Capture();
        var untrusted = trustedSnapshot with
        {
            Scope = trustedSnapshot.Scope with
            {
                Origin = new AdvisoryExecutionOrigin("other-principal", AdvisoryExecutionPurpose.Delegation)
            }
        };
        var untrustedService = trustedFixture.CreateService(
            new FixedContext(untrusted));
        Assert.Throws<InvalidOperationException>(() => untrustedService.Read(
            true, TestContext.Current.CancellationToken));

        var wrongExecution = trustedSnapshot with
        {
            Scope = trustedSnapshot.Scope with
            {
                Correlation = new UsageExecutionContextSnapshot(Id(4, 4), trustedFixture.AssignmentId)
            }
        };
        Assert.Throws<InvalidOperationException>(() => trustedFixture.CreateService(
            new FixedContext(wrongExecution)).Read(true, TestContext.Current.CancellationToken));

        var wrongAssignment = trustedSnapshot with
        {
            Scope = trustedSnapshot.Scope with
            {
                Correlation = new UsageExecutionContextSnapshot(trustedFixture.ExecutionId, Id(5, 5))
            }
        };
        Assert.Throws<InvalidOperationException>(() => trustedFixture.CreateService(
            new FixedContext(wrongAssignment)).Read(true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void MissingOrMismatchedApprovedScopeOrFileDeniesReadAndApply()
    {
        var scope = CreateScope();
        var file = CreateFile(scope);
        var missingScope = new Fixture(includeApprovedScope: false, file: file);
        var missingFile = new Fixture(scope: scope, includeFile: false);
        var mismatchedFile = new Fixture(
            scope: scope,
            file: CreateFile(CreateScope(repository: "another-repository")));

        foreach (var fixture in new[] { missingScope, missingFile, mismatchedFile })
        {
            Assert.Throws<InvalidOperationException>(() => fixture.Service.Read(
                true, TestContext.Current.CancellationToken));
            Assert.Throws<InvalidOperationException>(() => fixture.Service.Apply(
                new EngineeringReplacement(fixture.File.ContentSha256, "old", "new"),
                TestContext.Current.CancellationToken));
            Assert.Null(fixture.Service.FindCandidate(fixture.ExecutionId));
        }
    }

    [Fact]
    public void ReadAuthorityDoesNotGrantSeparateRemediationCapability()
    {
        var baseline = new SyntheticEmployeeDirectoryStore().Load();
        var engineer = baseline.RequireActive("SoftwareEngineer");
        var readOnlyEngineer = new Employee(
            engineer.Id,
            engineer.Role,
            engineer.IsActive,
            engineer.ConfiguredCapabilities.Where(capability =>
                capability != EmployeeCapability.ApplyIsolatedRemediation));
        var directory = new EmployeeDirectory(
            baseline.OrganizationId,
            baseline.Employees.Select(employee => employee.AgentKey == "SoftwareEngineer"
                ? readOnlyEngineer
                : employee));
        var fixture = new Fixture(directory: directory);

        Assert.Equal(Source, fixture.Service.Read(true, TestContext.Current.CancellationToken).Content);
        Assert.Throws<InvalidOperationException>(() => fixture.Service.Apply(
            new EngineeringReplacement(fixture.File.ContentSha256, "old", "new"),
            TestContext.Current.CancellationToken));
        Assert.Null(fixture.Service.FindCandidate(fixture.ExecutionId));
    }

    [Fact]
    public void DuplicateCandidateForExecutionIsRejectedWithoutReplacingRetainedEvidence()
    {
        var fixture = new Fixture();
        var replacement = new EngineeringReplacement(fixture.File.ContentSha256, "old", "new");
        var first = fixture.Service.Apply(replacement, TestContext.Current.CancellationToken);

        Assert.Throws<InvalidOperationException>(() => fixture.Service.Apply(
            replacement, TestContext.Current.CancellationToken));

        Assert.Same(first, fixture.Service.FindCandidate(fixture.ExecutionId));
        Assert.Equal(ToolAuditOutcome.Failed, fixture.Journal.Entries[^1].Outcome);
    }

    [Fact]
    public void CandidateRetentionIsBoundedAndRejectedOperationsPreserveState()
    {
        var fixture = new Fixture(startExecution: false);
        var replacement = new EngineeringReplacement(fixture.File.ContentSha256, "old", "new");
        var retained = new List<EngineeringCandidate>();

        for (var index = 1; index <= 32; index++)
        {
            var executionId = Id(6, index);
            var assignmentId = Id(7, index);
            fixture.StartExecution(executionId, assignmentId);
            retained.Add(fixture.Service.Apply(replacement, TestContext.Current.CancellationToken));
            fixture.Store.FinishAssignment(executionId, assignmentId, WorkAssignmentStatus.Completed);
            fixture.Store.Transition(executionId, ExecutionLifecycleStatus.Completed,
                ExecutionLifecycleReason.AdvisoryCompleted);
        }

        var overflowExecution = Id(6, 33);
        var overflowAssignment = Id(7, 33);
        fixture.StartExecution(overflowExecution, overflowAssignment);
        Assert.Throws<InvalidOperationException>(() => fixture.Service.Apply(
            replacement, TestContext.Current.CancellationToken));
        Assert.Null(fixture.Service.FindCandidate(overflowExecution));
        Assert.Same(retained[0], fixture.Service.FindCandidate(Id(6, 1)));
        Assert.Same(retained[^1], fixture.Service.FindCandidate(Id(6, 32)));
    }

    [Fact]
    public void PreCancellationAndInvalidatedAuthorityPreventPublication()
    {
        var cancelledFixture = new Fixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => cancelledFixture.Service.Apply(
            new EngineeringReplacement(cancelledFixture.File.ContentSha256, "old", "new"),
            cancellation.Token));
        Assert.Null(cancelledFixture.Service.FindCandidate(cancelledFixture.ExecutionId));

        var invalidatedFixture = new Fixture();
        var authorized = invalidatedFixture.Context.Capture();
        var invalidated = authorized with
        {
            Scope = authorized.Scope with
            {
                Correlation = new UsageExecutionContextSnapshot(
                    invalidatedFixture.ExecutionId,
                    Id(8, 8))
            }
        };
        var changingContext = new SequencedContext(authorized, invalidated);
        var service = invalidatedFixture.CreateService(changingContext);

        Assert.Throws<InvalidOperationException>(() => service.Apply(
            new EngineeringReplacement(invalidatedFixture.File.ContentSha256, "old", "new"),
            TestContext.Current.CancellationToken));
        Assert.Null(service.FindCandidate(invalidatedFixture.ExecutionId));
    }

    [Fact]
    public void AuthorizationAuditFailurePreventsCandidateCreation()
    {
        var journal = new FailingJournal(failOnAppend: 1);
        var fixture = new Fixture(journal: journal);
        var service = fixture.CreateService(journal: journal);

        Assert.Throws<InvalidOperationException>(() => service.Apply(
            new EngineeringReplacement(fixture.File.ContentSha256, "old", "new"),
            TestContext.Current.CancellationToken));

        Assert.Null(service.FindCandidate(fixture.ExecutionId));
    }

    [Fact]
    public void CompletionAuditFailurePreventsCandidatePublication()
    {
        var journal = new FailingJournal(failOnAppend: 2);
        var fixture = new Fixture(journal: journal);
        var service = fixture.CreateService(journal: journal);

        Assert.Throws<InvalidOperationException>(() => service.Apply(
            new EngineeringReplacement(fixture.File.ContentSha256, "old", "new"),
            TestContext.Current.CancellationToken));

        Assert.Null(service.FindCandidate(fixture.ExecutionId));
        Assert.Equal(2, journal.AppendCount);
    }

    private sealed class Fixture
    {
        internal EmployeeDirectory Directory { get; }
        internal PilotResourceScope Scope { get; }
        internal ApprovedEngineeringFile File { get; }
        internal InMemoryExecutionLifecycleStore Store { get; }
        internal MutableContext Context { get; }
        internal RecordingJournal Journal { get; }
        internal EngineeringWorkspaceService Service { get; }
        internal Guid ExecutionId { get; private set; }
        internal Guid AssignmentId { get; private set; }
        private readonly PilotResourceScope? _approvedScope;
        private readonly bool _includeFile;
        private readonly IToolAuditJournal _journal;

        internal Fixture(
            string role = "SoftwareEngineer",
            EmployeeDirectory? directory = null,
            PilotResourceScope? scope = null,
            PilotResourceScope? approvedScope = null,
            bool includeApprovedScope = true,
            ApprovedEngineeringFile? file = null,
            bool includeFile = true,
            IToolAuditJournal? journal = null,
            bool startExecution = true)
        {
            Directory = directory ?? new SyntheticEmployeeDirectoryStore().Load();
            Scope = scope ?? CreateScope();
            File = file ?? CreateFile(Scope);
            _approvedScope = includeApprovedScope ? approvedScope ?? Scope : null;
            _includeFile = includeFile;
            _journal = journal ?? new RecordingJournal();
            Journal = _journal as RecordingJournal ?? new RecordingJournal();
            Store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
            Context = new MutableContext();
            Service = CreateService();

            if (startExecution)
            {
                StartExecution(Id(1, 1), Id(2, 2), role);
            }
        }

        internal void StartExecution(
            Guid executionId,
            Guid assignmentId,
            string role = "SoftwareEngineer")
        {
            var employee = Directory.Employees.Single(item => item.AgentKey == role);
            var assignerRole = role == "CTO" ? "SRE" : "CTO";
            var origin = new AdvisoryExecutionOrigin(Operator, AdvisoryExecutionPurpose.Delegation);
            Store.Start(
                executionId,
                AdvisoryExecutionPurpose.Delegation,
                new WorkItemSeed(Directory.OrganizationId, "Synthetic engineering assignment")
                {
                    ResourceScope = Scope
                },
                origin);
            Store.RecordPlan(
                executionId,
                [new WorkAssignment(
                    assignmentId,
                    1,
                    Directory.Employees.Single(item => item.AgentKey == assignerRole).Id,
                    employee.Id,
                    role,
                    "Synthetic engineering task",
                    "Inspect and propose a synthetic change",
                    ["Preserve candidate evidence"],
                    [],
                    WorkAssignmentStatus.Planned)]);
            Store.StartAssignment(executionId, assignmentId);
            ExecutionId = executionId;
            AssignmentId = assignmentId;
            Context.Snapshot = new EmployeeExecutionSnapshot(
                Directory.OrganizationId,
                employee.Id,
                role,
                new ExecutionScopeSnapshot(
                    new UsageExecutionContextSnapshot(executionId, assignmentId),
                    origin));
        }

        internal EngineeringWorkspaceService CreateService(
            IEmployeeExecutionContext? context = null,
            IToolAuditJournal? journal = null) => new(
            context ?? Context,
            new ResourceAuthorization(
                Directory,
                Store,
                new ApprovedPilotResources(_approvedScope)),
            Directory,
            new ApprovedPilotResources(_approvedScope),
            journal ?? _journal,
            TimeProvider.System,
            Operator,
            _includeFile ? File : null);
    }

    private sealed class MutableContext : IEmployeeExecutionContext
    {
        internal EmployeeExecutionSnapshot Snapshot { get; set; } = null!;
        public EmployeeExecutionSnapshot Capture() => Snapshot;
    }

    private sealed class FixedContext(EmployeeExecutionSnapshot snapshot)
        : IEmployeeExecutionContext
    {
        public EmployeeExecutionSnapshot Capture() => snapshot;
    }

    private sealed class SequencedContext(
        EmployeeExecutionSnapshot first,
        EmployeeExecutionSnapshot subsequent) : IEmployeeExecutionContext
    {
        private int _calls;
        public EmployeeExecutionSnapshot Capture() =>
            Interlocked.Increment(ref _calls) == 1 ? first : subsequent;
    }

    private class RecordingJournal : IToolAuditJournal
    {
        private readonly List<ToolAuditEntry> _entries = [];
        public IReadOnlyList<ToolAuditEntry> Entries => _entries.ToArray();
        public virtual void Append(ToolAuditEntry entry) => _entries.Add(entry);
        public IReadOnlyList<ToolAuditEntry> GetEntries() => Entries;
    }

    private sealed class FailingJournal(int failOnAppend) : RecordingJournal
    {
        internal int AppendCount { get; private set; }
        public override void Append(ToolAuditEntry entry)
        {
            AppendCount++;
            if (AppendCount == failOnAppend)
            {
                throw new InvalidOperationException("synthetic audit failure");
            }

            base.Append(entry);
        }
    }
}
