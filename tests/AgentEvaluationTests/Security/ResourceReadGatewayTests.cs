using System.Text.Json;
using Moq;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class ResourceReadGatewayTests
{
    [Theory]
    [InlineData("SRE", ResourceReadOperation.ReadWebsiteDiagnostics)]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadRepositoryRevision)]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadWorkspaceRevision)]
    [InlineData("QAEngineer", ResourceReadOperation.ReadRepositoryRevision)]
    [InlineData("QAEngineer", ResourceReadOperation.ReadWorkspaceRevision)]
    public async Task AuthorizedReadIsAuditedBeforeExactlyOneDispatch(string role, ResourceReadOperation operation)
    {
        var f = new ResourceTestFixture(role);
        var journal = new TestJournal();
        var request = f.Request(operation);
        var terminal = new CountingTerminal((actual, _) =>
        {
            Assert.Equal(request, actual);
            var authorized = Assert.Single(journal.GetEntries());
            Assert.Equal(ToolAuditOutcome.Authorized, authorized.Outcome);
            Assert.Equal("PolicyAllowed", authorized.Reason);
            Assert.Equal(f.Snapshot.OrganizationId, authorized.OrganizationId);
            Assert.Equal(f.Snapshot.EmployeeId, authorized.EmployeeId);
            Assert.Equal(f.Snapshot.RegisteredAgentKey, authorized.AgentKey);
            Assert.Equal(f.ExecutionId, authorized.ExecutionId);
            Assert.Equal(f.AssignmentId, authorized.AssignmentId);
            Assert.Equal(request.ResourceId, authorized.ResourceId);
            Assert.Equal(request.Operation.ToString(), authorized.ToolName);
            Assert.Equal(ResourceAuthorization.PolicyVersion, authorized.PolicyVersion);
            Assert.NotEqual(Guid.Empty, authorized.InvocationId);
            return Task.FromResult("synthetic-result");
        });
        var result = await Gateway(f, journal, terminal).ReadAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal("synthetic-result", result);
        Assert.Equal(1, terminal.Calls);
        Assert.Equal(request, terminal.LastRequest);
        var entries = journal.GetEntries();
        Assert.Equal(2, entries.Count);
        Assert.Equal(ToolAuditOutcome.Completed, entries[1].Outcome);
        Assert.Equal("ReadCompleted", entries[1].Reason);
        Assert.Equal(entries[0].InvocationId, entries[1].InvocationId);
        Assert.Equal(entries[0] with { Outcome = entries[1].Outcome, Reason = entries[1].Reason,
            OccurredAtUtc = entries[1].OccurredAtUtc }, entries[1]);
    }

    [Theory]
    [InlineData("SRE", ResourceReadOperation.ReadRepositoryRevision)]
    [InlineData("SRE", ResourceReadOperation.ReadWorkspaceRevision)]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadWebsiteDiagnostics)]
    [InlineData("QAEngineer", ResourceReadOperation.ReadWebsiteDiagnostics)]
    [InlineData("CTO", ResourceReadOperation.ReadWebsiteDiagnostics)]
    [InlineData("CTO", ResourceReadOperation.ReadRepositoryRevision)]
    [InlineData("CTO", ResourceReadOperation.ReadWorkspaceRevision)]
    [InlineData("SRE", (ResourceReadOperation)0)]
    [InlineData("SRE", (ResourceReadOperation)999)]
    public async Task DeniedRoleOperationNeverDispatches(string role, ResourceReadOperation operation)
    {
        var f = new ResourceTestFixture(role);
        var journal = new TestJournal();
        var terminal = new CountingTerminal();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Gateway(f, journal, terminal).ReadAsync(
            f.Request(operation), TestContext.Current.CancellationToken));
        Assert.Equal(0, terminal.Calls);
        var entry = Assert.Single(journal.GetEntries());
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal(Enum.IsDefined(operation) ? "EmployeeCapabilityDenied" : "OperationNotAllowlisted", entry.Reason);
        Assert.Null(entry.ResourceId);
    }

    [Fact]
    public async Task ApprovedReadWithoutAdapterIsDenied()
    {
        var f = new ResourceTestFixture("SRE");
        var journal = new TestJournal();
        var gateway = new ResourceReadGateway(new FixedContext(f.Snapshot), f.Policy, journal,
            TimeProvider.System, ResourceTestFixture.Operator);
        await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.ReadAsync(
            f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), TestContext.Current.CancellationToken));
        var entry = Assert.Single(journal.GetEntries());
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal("ResourceAdapterUnavailable", entry.Reason);
    }

    [Theory]
    [InlineData("SRE", ResourceReadOperation.ReadWebsiteDiagnostics, "raw/secret?token=forbidden", null)]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadRepositoryRevision, "repo", "raw-revision-secret")]
    [InlineData("CTO", ResourceReadOperation.ReadWebsiteDiagnostics, "site", null)]
    [InlineData("SRE", (ResourceReadOperation)999, "raw-secret", null)]
    public async Task DeniedReadsNeverDispatchOrExposeRejectedArguments(string role,
        ResourceReadOperation operation, string resource, string? revision)
    {
        var f = new ResourceTestFixture(role);
        var journal = new TestJournal();
        var terminal = new CountingTerminal();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Gateway(f, journal, terminal).ReadAsync(
            new(operation, resource, revision), TestContext.Current.CancellationToken));
        Assert.Equal(0, terminal.Calls);
        var entry = Assert.Single(journal.GetEntries());
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Null(entry.ResourceId);
        var json = JsonSerializer.Serialize(entry);
        if (resource.Contains("raw", StringComparison.Ordinal)) Assert.DoesNotContain(resource, json);
        if (revision is not null) Assert.DoesNotContain(revision, json);
    }

    [Fact]
    public async Task PreCancellationDoesNotDispatch()
    {
        var f = new ResourceTestFixture("SRE");
        var journal = new TestJournal();
        var terminal = new CountingTerminal();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Gateway(f, journal, terminal)
            .ReadAsync(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), cts.Token));
        Assert.Equal(0, terminal.Calls);
        Assert.Equal(ToolAuditOutcome.Cancelled, Assert.Single(journal.GetEntries()).Outcome);
    }

    [Fact]
    public async Task CancellationDuringReadIsAudited()
    {
        var f = new ResourceTestFixture("SRE");
        var journal = new TestJournal();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new CountingTerminal(async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return "unreachable";
        });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var operation = Gateway(f, journal, terminal).ReadAsync(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), cts.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
            Assert.Equal(1, terminal.Calls);
            Assert.Equal(ToolAuditOutcome.Cancelled, journal.GetEntries().Last().Outcome);
        }
        finally { cts.Cancel(); }
    }

    [Fact]
    public async Task PolicyFailureIsAuditedAndPreventsDispatch()
    {
        var f = new ResourceTestFixture("SRE");
        var store = new Mock<IExecutionLifecycleStore>();
        store.Setup(s => s.GetWorkItem(f.ExecutionId)).Throws(new InvalidOperationException("synthetic policy failure"));
        var policy = new ResourceAuthorization(f.Directory, store.Object, new(f.Scope));
        var journal = new TestJournal();
        var terminal = new CountingTerminal();
        var gateway = new ResourceReadGateway(new FixedContext(f.Snapshot), policy, journal,
            TimeProvider.System, ResourceTestFixture.Operator, terminal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.ReadAsync(
            f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), TestContext.Current.CancellationToken));
        Assert.Equal(0, terminal.Calls);
        Assert.Equal("ResourcePolicyUnavailable", Assert.Single(journal.GetEntries()).Reason);
    }

    [Fact]
    public async Task TerminalFailureIsAudited()
    {
        var f = new ResourceTestFixture("SRE");
        var journal = new TestJournal();
        var terminal = new CountingTerminal((_, _) => Task.FromException<string>(new InvalidOperationException("synthetic terminal failure")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Gateway(f, journal, terminal).ReadAsync(
            f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), TestContext.Current.CancellationToken));
        Assert.Equal(1, terminal.Calls);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed }, journal.GetEntries().Select(e => e.Outcome));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task AuditFailurePreventsDispatchOrResultDelivery(int failingAppend, int expectedCalls)
    {
        var f = new ResourceTestFixture("SRE");
        var journal = new TestJournal { FailOnCall = failingAppend };
        var terminal = new CountingTerminal();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Gateway(f, journal, terminal)
            .ReadAsync(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), TestContext.Current.CancellationToken));
        Assert.Equal("synthetic audit failure", exception.Message);
        Assert.Equal(expectedCalls, terminal.Calls);
        Assert.DoesNotContain(journal.GetEntries(), e => e.Outcome == ToolAuditOutcome.Completed);
        if (failingAppend == 2)
            Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed }, journal.GetEntries().Select(e => e.Outcome));
    }

    [Fact]
    public async Task ChangedContextBeforeDispatchIsRejected()
    {
        var f = new ResourceTestFixture("SRE");
        var journal = new TestJournal();
        var terminal = new CountingTerminal();
        var context = new ChangingContext(f.Snapshot);
        var gateway = new ResourceReadGateway(context, f.Policy, journal, TimeProvider.System,
            ResourceTestFixture.Operator, terminal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.ReadAsync(
            f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), TestContext.Current.CancellationToken));
        Assert.Equal(0, terminal.Calls);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed }, journal.GetEntries().Select(e => e.Outcome));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidatedExecutionOrAssignmentPreventsResultDelivery(bool invalidateExecution)
    {
        var f = new ResourceTestFixture("SRE");
        var journal = new TestJournal();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new CountingTerminal(async (_, token) =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token);
            return "must-not-be-delivered";
        });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var operation = Gateway(f, journal, terminal).ReadAsync(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), timeout.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
            Assert.False(operation.IsCompleted);
            if (invalidateExecution)
                f.Store.Transition(f.ExecutionId, ExecutionLifecycleStatus.Cancelled, ExecutionLifecycleReason.Cancellation);
            else
                f.Store.FinishAssignment(f.ExecutionId, f.AssignmentId, WorkAssignmentStatus.Completed);
            release.TrySetResult();
            await Assert.ThrowsAsync<InvalidOperationException>(() => operation.WaitAsync(timeout.Token));
            Assert.Equal(1, terminal.Calls);
            Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed }, journal.GetEntries().Select(e => e.Outcome));
        }
        finally { release.TrySetResult(); timeout.Cancel(); }
    }

    private static ResourceReadGateway Gateway(ResourceTestFixture f, TestJournal journal, CountingTerminal terminal) =>
        new(new FixedContext(f.Snapshot), f.Policy, journal, TimeProvider.System, ResourceTestFixture.Operator, terminal);

    private sealed class FixedContext(EmployeeExecutionSnapshot snapshot) : IEmployeeExecutionContext
    {
        public EmployeeExecutionSnapshot Capture() => snapshot;
    }

    private sealed class ChangingContext(EmployeeExecutionSnapshot snapshot) : IEmployeeExecutionContext
    {
        private int _calls;
        public EmployeeExecutionSnapshot Capture() => ++_calls == 1 ? snapshot : snapshot with { EmployeeId = "other" };
    }

    private sealed class TestJournal : IToolAuditJournal
    {
        private readonly List<ToolAuditEntry> _entries = [];
        private int _calls;
        internal int FailOnCall { get; init; }
        public void Append(ToolAuditEntry entry)
        {
            if (++_calls == FailOnCall) throw new InvalidOperationException("synthetic audit failure");
            _entries.Add(entry);
        }
        public IReadOnlyList<ToolAuditEntry> GetEntries() => _entries.ToArray();
    }

    private sealed class CountingTerminal(Func<ResourceReadRequest, CancellationToken, Task<string>>? action = null)
        : IResourceReadTerminal
    {
        internal int Calls { get; private set; }
        internal ResourceReadRequest? LastRequest { get; private set; }
        public Task<string> ReadAsync(ResourceReadRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            LastRequest = request;
            return action is null ? Task.FromResult("synthetic-result") : action(request, cancellationToken);
        }
    }
}
