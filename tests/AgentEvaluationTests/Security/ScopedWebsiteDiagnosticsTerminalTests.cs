using Moq;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Organization.Contracts.Financial;

namespace AgentEvaluationTests.Security;

public sealed class ScopedWebsiteDiagnosticsTerminalTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string WebsiteId = "synthetic-website";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private const string SecretCanary = "SRE-TERMINAL-SECRET-CANARY";
    private static readonly DateTimeOffset Now =
        new(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ObservedAt =
        new(2026, 12, 26, 17, 55, 0, TimeSpan.Zero);

    [Fact]
    public async Task ApprovedReadReturnsExactEvidenceThroughOneScopedReaderCall()
    {
        var fixture = new TerminalFixture();
        var observation = fixture.ValidObservation;
        var reader = fixture.CreateReader(observation);
        var terminal = fixture.CreateTerminal(reader.Object);

        var result = await terminal.ReadAsync(
            fixture.Request,
            TestContext.Current.CancellationToken);

        reader.Verify(
            value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                TestContext.Current.CancellationToken),
            Times.Once);
        using var document = System.Text.Json.JsonDocument.Parse(result);
        var root = document.RootElement;
        Assert.Equal(observation.IncidentId, root.GetProperty("IncidentId").GetGuid());
        Assert.Equal(observation.ObservationId, root.GetProperty("ObservationId").GetGuid());
        Assert.Equal(OrganizationId, root.GetProperty("OrganizationId").GetString());
        Assert.Equal(WebsiteId, root.GetProperty("WebsiteId").GetString());
        Assert.Equal(ObservedAt, root.GetProperty("ObservedAtUtc").GetDateTimeOffset());
        Assert.Equal(WebsiteObservationOutcome.Degraded.ToString(), root.GetProperty("Outcome").GetString());
    }

    [Theory]
    [InlineData("missing-approved-scope")]
    [InlineData("wrong-role")]
    [InlineData("missing-capability")]
    [InlineData("missing-execution")]
    [InlineData("empty-execution")]
    [InlineData("unknown-execution")]
    [InlineData("inactive-execution")]
    [InlineData("missing-assignment")]
    [InlineData("empty-assignment")]
    [InlineData("unknown-assignment")]
    [InlineData("inactive-assignment")]
    [InlineData("untrusted-origin")]
    [InlineData("organization-mismatch")]
    [InlineData("website-mismatch")]
    [InlineData("unexpected-revision")]
    [InlineData("unsupported-operation")]
    public async Task AuthorityDenialNeverInvokesEvidenceReader(string variant)
    {
        var fixture = new TerminalFixture(
            role: variant == "wrong-role" ? "SoftwareEngineer" : "SRE",
            withoutDiagnosticCapability: variant == "missing-capability");
        var reader = fixture.CreateReader(fixture.ValidObservation);
        var snapshot = fixture.Snapshot;
        var approvedResources = fixture.ApprovedResources;
        var directory = fixture.Directory;
        var request = fixture.Request;

        switch (variant)
        {
            case "missing-approved-scope":
                approvedResources = new ApprovedPilotResources(null);
                break;
            case "missing-execution":
                snapshot = snapshot with
                {
                    Scope = snapshot.Scope with
                    {
                        Correlation = snapshot.Scope.Correlation with { ExecutionId = null }
                    }
                };
                break;
            case "empty-execution":
                snapshot = snapshot with
                {
                    Scope = snapshot.Scope with
                    {
                        Correlation = snapshot.Scope.Correlation with { ExecutionId = Guid.Empty }
                    }
                };
                break;
            case "unknown-execution":
                snapshot = snapshot with
                {
                    Scope = snapshot.Scope with
                    {
                        Correlation = snapshot.Scope.Correlation with
                        {
                            ExecutionId = Guid.Parse("d52bfa42-0e91-4f91-a858-1f24ae016402")
                        }
                    }
                };
                break;
            case "inactive-execution":
                fixture.Store.Transition(
                    fixture.ExecutionId,
                    ExecutionLifecycleStatus.Cancelled,
                    ExecutionLifecycleReason.Cancellation);
                break;
            case "missing-assignment":
                snapshot = snapshot with
                {
                    Scope = snapshot.Scope with
                    {
                        Correlation = snapshot.Scope.Correlation with { AssignmentId = null }
                    }
                };
                break;
            case "empty-assignment":
                snapshot = snapshot with
                {
                    Scope = snapshot.Scope with
                    {
                        Correlation = snapshot.Scope.Correlation with { AssignmentId = Guid.Empty }
                    }
                };
                break;
            case "unknown-assignment":
                snapshot = snapshot with
                {
                    Scope = snapshot.Scope with
                    {
                        Correlation = snapshot.Scope.Correlation with
                        {
                            AssignmentId = Guid.Parse("44aa0d76-221c-4a2b-8a57-1987f19c92b6")
                        }
                    }
                };
                break;
            case "inactive-assignment":
                fixture.Store.FinishAssignment(
                    fixture.ExecutionId,
                    fixture.AssignmentId,
                    WorkAssignmentStatus.Failed);
                break;
            case "untrusted-origin":
                snapshot = snapshot with
                {
                    Scope = snapshot.Scope with
                    {
                        Origin = new AdvisoryExecutionOrigin(
                            "synthetic-untrusted-operator",
                            AdvisoryExecutionPurpose.Delegation)
                    }
                };
                break;
            case "organization-mismatch":
                snapshot = snapshot with { OrganizationId = "another-organization" };
                break;
            case "website-mismatch":
                request = request with { ResourceId = "another-website" };
                break;
            case "unexpected-revision":
                request = request with { Revision = Revision };
                break;
            case "unsupported-operation":
                request = new ResourceReadRequest(
                    ResourceReadOperation.ReadRepositoryRevision,
                    "synthetic-repository",
                    Revision);
                break;
        }

        if (variant == "missing-capability")
        {
            directory = new EmployeeDirectory(
                fixture.Directory.OrganizationId,
                fixture.Directory.Employees.Select(employee => new Employee(
                    employee.Id,
                    employee.Role,
                    employee.IsActive,
                    employee.ConfiguredCapabilities.Where(capability =>
                        capability != EmployeeCapability.ReadWebsiteDiagnostics))));
        }

        var terminal = fixture.CreateTerminal(
            reader.Object,
            snapshot,
            approvedResources,
            directory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => terminal.ReadAsync(
            request,
            TestContext.Current.CancellationToken));

        reader.Verify(
            value => value.ReadLatestAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("empty-incident")]
    [InlineData("empty-observation")]
    [InlineData("cross-organization")]
    [InlineData("cross-website")]
    [InlineData("default-timestamp")]
    [InlineData("non-utc-timestamp")]
    [InlineData("future-timestamp")]
    [InlineData("undefined-outcome")]
    public async Task InvalidEvidenceIsNeverReturned(string variant)
    {
        var fixture = new TerminalFixture();
        IncidentObservation? observation = variant switch
        {
            "null" => null,
            "empty-incident" => fixture.ValidObservation with { IncidentId = Guid.Empty },
            "empty-observation" => fixture.ValidObservation with { ObservationId = Guid.Empty },
            "cross-organization" => fixture.ValidObservation with { OrganizationId = "another-organization" },
            "cross-website" => fixture.ValidObservation with { WebsiteId = "another-website" },
            "default-timestamp" => fixture.ValidObservation with { ObservedAtUtc = default },
            "non-utc-timestamp" => fixture.ValidObservation with
            {
                ObservedAtUtc = new DateTimeOffset(2026, 12, 26, 12, 55, 0, TimeSpan.FromHours(-5))
            },
            "future-timestamp" => fixture.ValidObservation with { ObservedAtUtc = Now.AddMinutes(1) },
            "undefined-outcome" => fixture.ValidObservation with { Outcome = (WebsiteObservationOutcome)999 },
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        var reader = fixture.CreateReader(observation);
        var terminal = fixture.CreateTerminal(reader.Object);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => terminal.ReadAsync(
            fixture.Request,
            TestContext.Current.CancellationToken));

        Assert.Equal("Website diagnostic evidence could not be retrieved.", exception.Message);
        reader.Verify(
            value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PreCancellationPreventsEvidenceRetrieval()
    {
        var fixture = new TerminalFixture();
        var reader = fixture.CreateReader(fixture.ValidObservation);
        var terminal = fixture.CreateTerminal(reader.Object);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => terminal.ReadAsync(
            fixture.Request,
            cancellation.Token));

        reader.Verify(
            value => value.ReadLatestAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CancellationDuringRetrievalPreventsResultDelivery()
    {
        var fixture = new TerminalFixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IncidentObservation?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new Mock<IWebsiteDiagnosticEvidenceReader>(MockBehavior.Strict);
        reader.Setup(value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()))
            .Returns((string organizationId, string websiteId, CancellationToken token) =>
            {
                entered.TrySetResult();
                return release.Task;
            });
        var terminal = fixture.CreateTerminal(reader.Object);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        var operation = terminal.ReadAsync(fixture.Request, cancellation.Token);

        await entered.Task.WaitAsync(
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);
        cancellation.Cancel();
        release.TrySetResult(fixture.ValidObservation);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        reader.Verify(
            value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                cancellation.Token),
            Times.Once);
    }

    [Fact]
    public async Task ChangedExecutionContextPreventsResultDelivery()
    {
        var fixture = new TerminalFixture();
        var context = new MutableExecutionContext(fixture.Snapshot);
        var reader = fixture.CreateReader(fixture.ValidObservation);
        reader.Setup(value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()))
            .Returns((string organizationId, string websiteId, CancellationToken token) =>
            {
                context.Snapshot = fixture.Snapshot with
                {
                    EmployeeId = "synthetic-different-employee"
                };
                return Task.FromResult<IncidentObservation?>(fixture.ValidObservation);
            });
        var terminal = fixture.CreateTerminal(reader.Object, context: context);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => terminal.ReadAsync(
            fixture.Request,
            TestContext.Current.CancellationToken));

        Assert.Equal("Website diagnostic evidence could not be retrieved.", exception.Message);
        reader.Verify(
            value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task InvalidatedExecutionPreventsResultDelivery()
    {
        var fixture = new TerminalFixture();
        var reader = fixture.CreateReader(fixture.ValidObservation);
        reader.Setup(value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()))
            .Returns((string organizationId, string websiteId, CancellationToken token) =>
            {
                fixture.Store.Transition(
                    fixture.ExecutionId,
                    ExecutionLifecycleStatus.Cancelled,
                    ExecutionLifecycleReason.Cancellation);
                return Task.FromResult<IncidentObservation?>(fixture.ValidObservation);
            });
        var terminal = fixture.CreateTerminal(reader.Object);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => terminal.ReadAsync(
            fixture.Request,
            TestContext.Current.CancellationToken));

        Assert.Equal("Website diagnostic evidence could not be retrieved.", exception.Message);
        reader.Verify(
            value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ReaderExceptionDetailsAreSanitized()
    {
        var fixture = new TerminalFixture();
        var reader = new Mock<IWebsiteDiagnosticEvidenceReader>(MockBehavior.Strict);
        reader.Setup(value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException($"synthetic reader failure {SecretCanary}"));
        var terminal = fixture.CreateTerminal(reader.Object);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => terminal.ReadAsync(
            fixture.Request,
            TestContext.Current.CancellationToken));

        Assert.Equal("Website diagnostic evidence could not be retrieved.", exception.Message);
        Assert.DoesNotContain(SecretCanary, exception.ToString(), StringComparison.Ordinal);
        reader.Verify(
            value => value.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private sealed class TerminalFixture
    {
        private static readonly Guid FixedExecutionId =
            Guid.Parse("41a0ac7e-f2c8-4ed1-8c4d-31064ac870d2");
        private static readonly Guid FixedAssignmentId =
            Guid.Parse("d0fa430a-9292-4c79-a9a8-262f683090d8");

        internal EmployeeDirectory Directory { get; }
        internal PilotResourceScope Scope { get; }
        internal ApprovedPilotResources ApprovedResources { get; }
        internal InMemoryExecutionLifecycleStore Store { get; }
        internal EmployeeExecutionSnapshot Snapshot { get; }
        internal ResourceReadRequest Request => new(
            ResourceReadOperation.ReadWebsiteDiagnostics,
            WebsiteId);
        internal Guid ExecutionId => FixedExecutionId;
        internal Guid AssignmentId => FixedAssignmentId;
        internal IncidentObservation ValidObservation => new(
            Guid.Parse("28590999-0c8b-4814-9952-b968720a39f9"),
            Guid.Parse("a8ec32c1-9186-438e-a839-248893f9a800"),
            OrganizationId,
            WebsiteId,
            ObservedAt,
            WebsiteObservationOutcome.Degraded);

        internal TerminalFixture(
            string role = "SRE",
            bool withoutDiagnosticCapability = false)
        {
            var sourceDirectory = new SyntheticEmployeeDirectoryStore().Load();
            Directory = withoutDiagnosticCapability
                ? new EmployeeDirectory(
                    sourceDirectory.OrganizationId,
                    sourceDirectory.Employees.Select(employee => new Employee(
                        employee.Id,
                        employee.Role,
                        employee.IsActive,
                        employee.ConfiguredCapabilities.Where(capability =>
                            capability != EmployeeCapability.ReadWebsiteDiagnostics))))
                : sourceDirectory;
            Scope = new PilotResourceScope(
                OrganizationId,
                WebsiteId,
                "synthetic-repository",
                Revision,
                "synthetic-engineering-workspace",
                "synthetic-qa-workspace");
            ApprovedResources = new ApprovedPilotResources(Scope);
            var employee = Directory.RequireActive(role);
            var origin = new AdvisoryExecutionOrigin(
                LocalOperatorAuthenticationHandler.OperatorSubject,
                AdvisoryExecutionPurpose.Delegation);
            Store = new InMemoryExecutionLifecycleStore(new FixedTimeProvider(Now));
            Store.Start(
                FixedExecutionId,
                AdvisoryExecutionPurpose.Delegation,
                new WorkItemSeed(OrganizationId, "Read synthetic website evidence")
                {
                    ResourceScope = Scope
                },
                origin);
            Store.RecordPlan(
                FixedExecutionId,
                [new WorkAssignment(
                    FixedAssignmentId,
                    1,
                    Directory.RequireActive("CTO").Id,
                    employee.Id,
                    role,
                    "Synthetic diagnostic read",
                    "Read synthetic evidence only",
                    ["Preserve evidence identifiers"],
                    [],
                    WorkAssignmentStatus.Planned)]);
            Store.StartAssignment(FixedExecutionId, FixedAssignmentId);
            Snapshot = new EmployeeExecutionSnapshot(
                OrganizationId,
                employee.Id,
                role,
                new ExecutionScopeSnapshot(
                    new UsageExecutionContextSnapshot(FixedExecutionId, FixedAssignmentId),
                    origin));
        }

        internal Mock<IWebsiteDiagnosticEvidenceReader> CreateReader(
            IncidentObservation? observation)
        {
            var reader = new Mock<IWebsiteDiagnosticEvidenceReader>(MockBehavior.Strict);
            reader.Setup(value => value.ReadLatestAsync(
                    OrganizationId,
                    WebsiteId,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(observation);
            return reader;
        }

        internal ScopedWebsiteDiagnosticsTerminal CreateTerminal(
            IWebsiteDiagnosticEvidenceReader reader,
            EmployeeExecutionSnapshot? snapshot = null,
            ApprovedPilotResources? approvedResources = null,
            EmployeeDirectory? directory = null,
            IEmployeeExecutionContext? context = null)
        {
            var selectedContext = context ?? new MutableExecutionContext(snapshot ?? Snapshot);
            return new ScopedWebsiteDiagnosticsTerminal(
                selectedContext,
                new ResourceAuthorization(
                    directory ?? Directory,
                    Store,
                    approvedResources ?? ApprovedResources),
                approvedResources ?? ApprovedResources,
                reader,
                new FixedTimeProvider(Now));
        }
    }

    private sealed class MutableExecutionContext(EmployeeExecutionSnapshot initial)
        : IEmployeeExecutionContext
    {
        internal EmployeeExecutionSnapshot Snapshot { get; set; } = initial;
        public EmployeeExecutionSnapshot Capture() => Snapshot;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
