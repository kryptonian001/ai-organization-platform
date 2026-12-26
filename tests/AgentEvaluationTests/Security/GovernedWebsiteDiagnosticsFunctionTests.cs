using System.Text.Json;
using Moq;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Microsoft.Extensions.AI;
using Organization.Contracts.Financial;

namespace AgentEvaluationTests.Security;

public sealed class GovernedWebsiteDiagnosticsFunctionTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string WebsiteId = "synthetic-website";
    private static readonly DateTimeOffset ObservedAt =
        new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SchemaHasNoCallerControlledTargetArguments()
    {
        var fixture = new FunctionFixture();
        var function = fixture.CreateFunction();
        var schema = function.JsonSchema;

        Assert.Equal("ReadWebsiteDiagnostics", function.Name);
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.Empty(schema.GetProperty("properties").EnumerateObject());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public async Task AuthorizedInvocationUsesApprovedTargetAndCorrelatesAuditRecords()
    {
        var fixture = new FunctionFixture();
        var function = fixture.CreateFunction();

        var result = await function.InvokeAsync(
            new AIFunctionArguments(),
            TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.IsType<string>(result));
        var root = document.RootElement;
        Assert.Equal(fixture.Observation.IncidentId, root.GetProperty("IncidentId").GetGuid());
        Assert.Equal(fixture.Observation.ObservationId, root.GetProperty("ObservationId").GetGuid());
        Assert.Equal(OrganizationId, root.GetProperty("OrganizationId").GetString());
        Assert.Equal(WebsiteId, root.GetProperty("WebsiteId").GetString());
        Assert.Equal(ObservedAt, root.GetProperty("ObservedAtUtc").GetDateTimeOffset());
        Assert.Equal(WebsiteObservationOutcome.Healthy.ToString(), root.GetProperty("Outcome").GetString());

        fixture.Reader.Verify(
            reader => reader.ReadLatestAsync(
                OrganizationId,
                WebsiteId,
                TestContext.Current.CancellationToken),
            Times.Once);
        var entries = fixture.Journal.GetEntries();
        Assert.Equal(2, entries.Count);
        Assert.Equal(ToolAuditOutcome.Authorized, entries[0].Outcome);
        Assert.Equal(ToolAuditOutcome.Completed, entries[1].Outcome);
        Assert.Equal(entries[0].InvocationId, entries[1].InvocationId);
        foreach (var entry in entries)
        {
            Assert.Equal(OrganizationId, entry.OrganizationId);
            Assert.Equal(fixture.EmployeeId, entry.EmployeeId);
            Assert.Equal("SRE", entry.AgentKey);
            Assert.Equal(fixture.ExecutionId, entry.ExecutionId);
            Assert.Equal(fixture.AssignmentId, entry.AssignmentId);
            Assert.Equal(ResourceReadOperation.ReadWebsiteDiagnostics.ToString(), entry.ToolName);
            Assert.Equal(WebsiteId, entry.ResourceId);
        }
    }

    [Fact]
    public async Task UnexpectedArgumentsAreAuditedAndNeverDispatched()
    {
        var fixture = new FunctionFixture();
        var function = fixture.CreateFunction();
        var arguments = new AIFunctionArguments(
            new Dictionary<string, object?> { ["websiteId"] = "caller-selected-website" });

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await function.InvokeAsync(
            arguments,
            TestContext.Current.CancellationToken));

        fixture.Reader.Verify(
            reader => reader.ReadLatestAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        var entry = Assert.Single(fixture.Journal.GetEntries());
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Null(entry.ResourceId);
        Assert.DoesNotContain("caller-selected-website", JsonSerializer.Serialize(entry));
    }

    [Fact]
    public async Task FailedAuthorizationPreventsSuccessfulResultDelivery()
    {
        var fixture = new FunctionFixture(role: "SoftwareEngineer");
        var function = fixture.CreateFunction();

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await function.InvokeAsync(
            new AIFunctionArguments(),
            TestContext.Current.CancellationToken));

        fixture.Reader.Verify(
            reader => reader.ReadLatestAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Equal(ToolAuditOutcome.Denied, Assert.Single(fixture.Journal.GetEntries()).Outcome);
    }

    [Fact]
    public async Task FailedAuthorizationAuditPreventsDispatchAndResultDelivery()
    {
        var fixture = new FunctionFixture(journal: new FailingJournal());
        var function = fixture.CreateFunction();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await function.InvokeAsync(
                new AIFunctionArguments(),
                TestContext.Current.CancellationToken));

        Assert.Equal("synthetic audit failure", exception.Message);
        Assert.Equal(1, ((FailingJournal)fixture.Journal).AppendCount);
        fixture.Reader.Verify(
            reader => reader.ReadLatestAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task InvalidEvidencePreventsSuccessfulResultDeliveryAndCompletionAudit()
    {
        var fixture = new FunctionFixture(
            observation: new IncidentObservation(
                Guid.Empty,
                Guid.Parse("04d1af99-26b8-471c-949a-93ae1752a013"),
                OrganizationId,
                WebsiteId,
                ObservedAt,
                WebsiteObservationOutcome.Healthy));
        var function = fixture.CreateFunction();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await function.InvokeAsync(
                new AIFunctionArguments(),
                TestContext.Current.CancellationToken));

        Assert.Equal("Website diagnostic evidence could not be retrieved.", exception.Message);
        var entries = fixture.Journal.GetEntries();
        Assert.Equal(
            new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed },
            entries.Select(entry => entry.Outcome));
        Assert.DoesNotContain(entries, entry => entry.Outcome == ToolAuditOutcome.Completed);
    }

    private sealed class FunctionFixture
    {
        private static readonly string Revision =
            "0123456789abcdef0123456789abcdef01234567";
        private static readonly Guid Execution =
            Guid.Parse("ea52b527-a41a-4d92-b45d-58c2d79dcfc0");
        private static readonly Guid Assignment =
            Guid.Parse("79210921-0147-487e-98ea-b01c7a6aebbb");

        internal EmployeeDirectory Directory { get; }
        internal PilotResourceScope Scope { get; }
        internal InMemoryExecutionLifecycleStore Store { get; }
        internal EmployeeExecutionSnapshot Snapshot { get; }
        internal RecordingJournal DefaultJournal { get; } = new();
        internal IToolAuditJournal Journal { get; }
        internal Mock<IWebsiteDiagnosticEvidenceReader> Reader { get; }
        internal IncidentObservation Observation { get; }
        internal Guid ExecutionId => Execution;
        internal Guid AssignmentId => Assignment;
        internal string EmployeeId { get; }

        internal FunctionFixture(
            string role = "SRE",
            IToolAuditJournal? journal = null,
            IncidentObservation? observation = null)
        {
            Directory = new SyntheticEmployeeDirectoryStore().Load();
            Scope = new PilotResourceScope(
                OrganizationId,
                WebsiteId,
                "synthetic-repository",
                Revision,
                "synthetic-engineering-workspace",
                "synthetic-qa-workspace");
            var employee = Directory.RequireActive(role);
            EmployeeId = employee.Id;
            var origin = new AdvisoryExecutionOrigin(
                LocalOperatorAuthenticationHandler.OperatorSubject,
                AdvisoryExecutionPurpose.Delegation);
            Store = new InMemoryExecutionLifecycleStore(new FixedTimeProvider(ObservedAt.AddMinutes(5)));
            Store.Start(
                Execution,
                AdvisoryExecutionPurpose.Delegation,
                new WorkItemSeed(OrganizationId, "Read approved website evidence")
                {
                    ResourceScope = Scope
                },
                origin);
            Store.RecordPlan(
                Execution,
                [new WorkAssignment(
                    Assignment,
                    1,
                    Directory.RequireActive("CTO").Id,
                    employee.Id,
                    role,
                    "Synthetic evidence read",
                    "Read only the approved website evidence",
                    ["Retain the observation identity"],
                    [],
                    WorkAssignmentStatus.Planned)]);
            Store.StartAssignment(Execution, Assignment);
            Snapshot = new EmployeeExecutionSnapshot(
                OrganizationId,
                employee.Id,
                role,
                new ExecutionScopeSnapshot(
                    new UsageExecutionContextSnapshot(Execution, Assignment),
                    origin));
            Journal = journal ?? DefaultJournal;
            Observation = observation ?? new IncidentObservation(
                Guid.Parse("9c3cf8f5-0183-43ef-a022-790323e132e9"),
                Guid.Parse("207de7f5-340f-4f21-a62a-4d1882b32b1b"),
                OrganizationId,
                WebsiteId,
                ObservedAt,
                WebsiteObservationOutcome.Healthy);
            Reader = new Mock<IWebsiteDiagnosticEvidenceReader>(MockBehavior.Strict);
            Reader.Setup(value => value.ReadLatestAsync(
                    OrganizationId,
                    WebsiteId,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(Observation);
        }

        internal GovernedWebsiteDiagnosticsFunction CreateFunction()
        {
            var authorization = new ResourceAuthorization(
                Directory,
                Store,
                new ApprovedPilotResources(Scope));
            var terminal = new ScopedWebsiteDiagnosticsTerminal(
                new FixedExecutionContext(Snapshot),
                authorization,
                new ApprovedPilotResources(Scope),
                Reader.Object,
                new FixedTimeProvider(ObservedAt.AddMinutes(5)));
            var gateway = new ResourceReadGateway(
                new FixedExecutionContext(Snapshot),
                authorization,
                Journal,
                new FixedTimeProvider(ObservedAt.AddMinutes(5)),
                LocalOperatorAuthenticationHandler.OperatorSubject,
                terminal);
            return new GovernedWebsiteDiagnosticsFunction(gateway, Scope.WebsiteId);
        }
    }

    private sealed class FixedExecutionContext(EmployeeExecutionSnapshot snapshot)
        : IEmployeeExecutionContext
    {
        public EmployeeExecutionSnapshot Capture() => snapshot;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class RecordingJournal : IToolAuditJournal
    {
        private readonly List<ToolAuditEntry> _entries = [];

        public void Append(ToolAuditEntry entry) => _entries.Add(entry);
        public IReadOnlyList<ToolAuditEntry> GetEntries() => _entries.ToArray();
    }

    private sealed class FailingJournal : IToolAuditJournal
    {
        internal int AppendCount { get; private set; }
        public void Append(ToolAuditEntry entry)
        {
            AppendCount++;
            throw new InvalidOperationException("synthetic audit failure");
        }
        public IReadOnlyList<ToolAuditEntry> GetEntries() => [];
    }
}
