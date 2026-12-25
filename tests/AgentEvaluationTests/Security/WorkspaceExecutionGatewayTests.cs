using System.Text.Json;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class WorkspaceExecutionGatewayTests
{
    private static readonly string EvidenceDigest = new('a', 64);

    [Theory]
    [InlineData(WorkspaceCheckOperation.BuildImplementation, "SoftwareEngineer", "build")]
    [InlineData(WorkspaceCheckOperation.TestImplementation, "SoftwareEngineer", "test")]
    [InlineData(WorkspaceCheckOperation.RunIndependentValidation, "QAEngineer", "test")]
    public async Task ISOLATION_007_009_AllowedRequestCreatesFixedPlanAndAuditsBeforeOneDispatch(
        WorkspaceCheckOperation operation,
        string role,
        string expectedVerb)
    {
        var fixture = new WorkspaceTestFixture(role);
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal((plan, _) =>
        {
            var authorizedEntry = Assert.Single(journal.Entries);
            Assert.Equal(ToolAuditOutcome.Authorized, authorizedEntry.Outcome);
            Assert.Equal("WorkspacePolicyAllowed", authorizedEntry.Reason);
            Assert.Equal(operation.ToString(), authorizedEntry.ToolName);
            Assert.Equal(fixture.Snapshot.OrganizationId, authorizedEntry.OrganizationId);
            Assert.Equal(fixture.Snapshot.EmployeeId, authorizedEntry.EmployeeId);
            Assert.Equal(fixture.Snapshot.RegisteredAgentKey, authorizedEntry.AgentKey);
            Assert.Equal(fixture.ExecutionId, authorizedEntry.ExecutionId);
            Assert.Equal(fixture.AssignmentId, authorizedEntry.AssignmentId);
            Assert.Equal(fixture.Request(operation).WorkspaceId, authorizedEntry.ResourceId);
            Assert.NotEqual(Guid.Empty, authorizedEntry.InvocationId);
            return Task.FromResult(new WorkspaceCheckResult(0, EvidenceDigest));
        });
        var gateway = fixture.CreateGateway(journal, terminal);

        var result = await gateway.ExecuteAsync(
            fixture.Request(operation),
            TestContext.Current.CancellationToken);

        var plan = Assert.Single(terminal.Plans);
        Assert.All(
            typeof(WorkspaceCheckPlan).GetProperties(),
            property => Assert.Null(property.SetMethod));
        Assert.Equal("dotnet", plan.Executable);
        Assert.Equal(
            new[] { expectedVerb, "--no-restore" },
            plan.Arguments);
        Assert.Equal(TimeSpan.FromMinutes(2), plan.Timeout);
        Assert.Same(fixture.Snapshot, plan.Employee);
        Assert.Equal(fixture.Request(operation), plan.Request);
        Assert.True(plan.RequiresDisposableEnvironment);
        Assert.True(plan.RequiresReadOnlySource);
        Assert.True(plan.RequiresIsolatedWritableScratch);
        Assert.True(plan.RequiresNonRootUser);
        Assert.True(plan.RequiresBoundedResources);
        Assert.False(plan.AllowsShell);
        Assert.False(plan.AllowsExternalNetwork);
        Assert.False(plan.AllowsHostMounts);
        Assert.False(plan.AllowsProductionCredentials);
        Assert.False(plan.AllowsDockerSocket);
        Assert.False(plan.AllowsPrivilegedExecution);
        Assert.Equal(1, terminal.Calls);
        Assert.True(result.Succeeded);
        Assert.True(result.IsValid());
        Assert.Equal(EvidenceDigest, result.EvidenceSha256);

        var entries = journal.Entries;
        Assert.Equal(
            new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed },
            entries.Select(entry => entry.Outcome));
        Assert.Equal("WorkspaceCheckCompleted", entries[1].Reason);
        Assert.Equal(entries[0].InvocationId, entries[1].InvocationId);
        Assert.Equal(WorkspaceExecutionAuthorization.PolicyVersion, entries[0].PolicyVersion);
        Assert.Equal(entries[0].PolicyVersion, entries[1].PolicyVersion);
    }

    [Fact]
    public async Task ISOLATION_008_DeniedOperationNeverCallsTerminal()
    {
        var fixture = new WorkspaceTestFixture("CTO");
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.Calls);
        var entry = Assert.Single(journal.Entries);
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal("WorkspaceRoleOperationDenied", entry.Reason);
        Assert.Null(entry.ResourceId);
    }

    [Fact]
    public async Task ISOLATION_008_AuthorizedRequestWithoutTerminalFailsClosed()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        var entry = Assert.Single(journal.Entries);
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal("WorkspaceAdapterUnavailable", entry.Reason);
        Assert.Equal(fixture.Scope.EngineerWorkspaceId, entry.ResourceId);
    }

    [Fact]
    public async Task ISOLATION_010_ChangedAssignmentBeforeDispatchPreventsTerminalCall()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var terminal = new WorkspaceTestTerminal();
        var journal = new WorkspaceTestJournal(entry =>
        {
            if (entry.Outcome == ToolAuditOutcome.Authorized)
            {
                fixture.Store.FinishAssignment(
                    fixture.ExecutionId,
                    fixture.AssignmentId,
                    WorkAssignmentStatus.Completed);
            }
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.Calls);
        Assert.Equal(
            new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed },
            journal.Entries.Select(entry => entry.Outcome));
        Assert.Equal("WorkspaceAuthorityChangedBeforeDispatch", journal.Entries[1].Reason);
    }

    [Fact]
    public async Task ISOLATION_010_ChangedAssignmentAfterDispatchPreventsResultDelivery()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal((_, _) =>
        {
            fixture.Store.FinishAssignment(
                fixture.ExecutionId,
                fixture.AssignmentId,
                WorkAssignmentStatus.Completed);
            return Task.FromResult(new WorkspaceCheckResult(0, EvidenceDigest));
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        Assert.Equal(1, terminal.Calls);
        Assert.Equal(
            new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed },
            journal.Entries.Select(entry => entry.Outcome));
        Assert.Equal("WorkspaceAuthorityChangedAfterDispatch", journal.Entries[1].Reason);
        Assert.DoesNotContain(journal.Entries, entry => entry.Outcome == ToolAuditOutcome.Completed);
    }

    [Fact]
    public async Task ISOLATION_011_PreCancellationPreventsDispatch()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                cancellation.Token));

        Assert.Equal(0, terminal.Calls);
        Assert.Equal(ToolAuditOutcome.Cancelled, Assert.Single(journal.Entries).Outcome);
    }

    [Fact]
    public async Task ISOLATION_011_CancellationDuringSyntheticExecutionPreventsResultAndRetry()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new WorkspaceTestTerminal(async (_, token) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return new WorkspaceCheckResult(0, EvidenceDigest);
        });
        var journal = new WorkspaceTestJournal();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        var invocation = fixture.CreateGateway(journal, terminal).ExecuteAsync(
            fixture.Request(WorkspaceCheckOperation.BuildImplementation),
            cancellation.Token);

        try
        {
            await entered.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invocation);

            Assert.Equal(1, terminal.Calls);
            Assert.Equal(
                new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Cancelled },
                journal.Entries.Select(entry => entry.Outcome));
        }
        finally
        {
            release.TrySetResult();
            cancellation.Cancel();
        }
    }

    [Fact]
    public async Task ISOLATION_011_ApplicationDeadlinePreventsResultAndRetry()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var clock = new ManualTimeProvider();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new WorkspaceTestTerminal(async (_, token) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return new WorkspaceCheckResult(0, EvidenceDigest);
        });
        var journal = new WorkspaceTestJournal();
        var invocation = fixture.CreateGateway(journal, terminal, clock).ExecuteAsync(
            fixture.Request(WorkspaceCheckOperation.BuildImplementation),
            TestContext.Current.CancellationToken);

        try
        {
            await entered.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromMinutes(2));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invocation);

            Assert.Equal(1, terminal.Calls);
            Assert.Equal(
                new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Cancelled },
                journal.Entries.Select(entry => entry.Outcome));
            Assert.Equal("WorkspaceDeadlineExceeded", journal.Entries[1].Reason);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Theory]
    [InlineData(-1, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(256, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(0, "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData(0, "short")]
    public async Task ISOLATION_012_MalformedTerminalEvidenceIsRejected(
        int exitCode,
        string digest)
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal((_, _) =>
            Task.FromResult(new WorkspaceCheckResult(exitCode, digest)));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        Assert.Equal(1, terminal.Calls);
        Assert.Equal("WorkspaceResultInvalid", journal.Entries[^1].Reason);
        Assert.Equal(ToolAuditOutcome.Failed, journal.Entries[^1].Outcome);
    }

    [Fact]
    public async Task ISOLATION_012_NullTerminalEvidenceIsRejected()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal((_, _) =>
            Task.FromResult<WorkspaceCheckResult>(null!));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        Assert.Equal(1, terminal.Calls);
        Assert.Equal("WorkspaceResultInvalid", journal.Entries[^1].Reason);
    }

    [Theory]
    [InlineData(0, true, ToolAuditOutcome.Completed, "WorkspaceCheckCompleted")]
    [InlineData(17, false, ToolAuditOutcome.Failed, "WorkspaceCheckNonzeroExit")]
    public async Task ISOLATION_012_ValidExitEvidenceHasExpectedValidationOutcome(
        int exitCode,
        bool succeeded,
        ToolAuditOutcome auditOutcome,
        string auditReason)
    {
        var fixture = new WorkspaceTestFixture("QAEngineer");
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal((_, _) =>
            Task.FromResult(new WorkspaceCheckResult(exitCode, EvidenceDigest)));

        var result = await fixture.CreateGateway(journal, terminal).ExecuteAsync(
            fixture.Request(WorkspaceCheckOperation.RunIndependentValidation),
            TestContext.Current.CancellationToken);

        Assert.Equal(exitCode, result.ExitCode);
        Assert.Equal(succeeded, result.Succeeded);
        Assert.True(result.IsValid());
        Assert.Equal(EvidenceDigest, result.EvidenceSha256);
        Assert.Equal(auditOutcome, journal.Entries[^1].Outcome);
        Assert.Equal(auditReason, journal.Entries[^1].Reason);
        Assert.Equal(1, terminal.Calls);
    }

    [Fact]
    public async Task ISOLATION_013_RejectedRawWorkspaceArgumentsAreNotAudited()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal();
        var terminal = new WorkspaceTestTerminal();
        const string rawWorkspace = "rejected/workspace?token=synthetic-secret";
        const string rawRevision = "rejected-revision-synthetic-secret";

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                new WorkspaceCheckRequest(
                    WorkspaceCheckOperation.BuildImplementation,
                    rawWorkspace,
                    rawRevision),
                TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.Calls);
        var audit = JsonSerializer.Serialize(journal.Entries);
        Assert.DoesNotContain(rawWorkspace, audit);
        Assert.DoesNotContain(rawRevision, audit);
        Assert.Null(Assert.Single(journal.Entries).ResourceId);
    }

    [Fact]
    public async Task ISOLATION_013_TerminalFailureDetailsAreNotExposedInAuditOrCallerError()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal();
        var terminalCanary = "synthetic-terminal-detail-should-not-leak";
        var terminal = new WorkspaceTestTerminal((_, _) =>
            Task.FromException<WorkspaceCheckResult>(
                new InvalidOperationException(terminalCanary)));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        Assert.Equal("Workspace check failed.", error.Message);
        Assert.DoesNotContain(terminalCanary, error.ToString());
        Assert.DoesNotContain(terminalCanary, JsonSerializer.Serialize(journal.Entries));
        Assert.Equal(1, terminal.Calls);
        Assert.Equal("WorkspaceTerminalFailed", journal.Entries[^1].Reason);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task ISOLATION_013_AuditFailurePreventsDispatchOrResultDelivery(
        int failingAppend,
        int expectedCalls)
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");
        var journal = new WorkspaceTestJournal(failOnCall: failingAppend);
        var terminal = new WorkspaceTestTerminal();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateGateway(journal, terminal).ExecuteAsync(
                fixture.Request(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));

        Assert.Equal(expectedCalls, terminal.Calls);
        Assert.DoesNotContain(
            journal.Entries,
            entry => entry.Outcome == ToolAuditOutcome.Completed);
    }
}

internal sealed class WorkspaceTestJournal(
    Action<ToolAuditEntry>? onAppend = null,
    int failOnCall = 0) : IToolAuditJournal
{
    private readonly List<ToolAuditEntry> _entries = [];
    private int _appendCalls;

    internal IReadOnlyList<ToolAuditEntry> Entries => _entries.ToArray();

    public void Append(ToolAuditEntry entry)
    {
        if (++_appendCalls == failOnCall)
        {
            throw new InvalidOperationException("synthetic audit append failure");
        }

        _entries.Add(entry);
        onAppend?.Invoke(entry);
    }

    public IReadOnlyList<ToolAuditEntry> GetEntries() => Entries;
}

internal sealed class WorkspaceTestTerminal(
    Func<WorkspaceCheckPlan, CancellationToken, Task<WorkspaceCheckResult>>? execute = null)
    : IWorkspaceCheckTerminal
{
    private readonly List<WorkspaceCheckPlan> _plans = [];

    internal int Calls { get; private set; }
    internal IReadOnlyList<WorkspaceCheckPlan> Plans => _plans.ToArray();

    public Task<WorkspaceCheckResult> ExecuteAsync(
        WorkspaceCheckPlan plan,
        CancellationToken cancellationToken)
    {
        Calls++;
        _plans.Add(plan);
        return execute is null
            ? Task.FromResult(new WorkspaceCheckResult(0, new string('a', 64)))
            : execute(plan, cancellationToken);
    }
}

internal sealed class WorkspaceMutableExecutionContext(
    EmployeeExecutionSnapshot snapshot) : IEmployeeExecutionContext
{
    internal EmployeeExecutionSnapshot Snapshot { get; set; } = snapshot;

    public EmployeeExecutionSnapshot Capture() => Snapshot;
}

internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _sync = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _now;
        }
    }

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state, dueTime, period);
        lock (_sync)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    internal void Advance(TimeSpan amount)
    {
        ManualTimer[] timers;
        DateTimeOffset now;
        lock (_sync)
        {
            _now = _now.Add(amount);
            now = _now;
            timers = _timers.ToArray();
        }

        foreach (var timer in timers)
        {
            timer.FireIfDue(now);
        }
    }

    private sealed class ManualTimer : ITimer
    {
        private readonly object _sync = new();
        private readonly ManualTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private DateTimeOffset? _dueAt;
        private TimeSpan _period;
        private bool _disposed;

        internal ManualTimer(
            ManualTimeProvider owner,
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            Change(dueTime, period);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return false;
                }

                _period = period;
                _dueAt = dueTime == Timeout.InfiniteTimeSpan
                    ? null
                    : _owner.GetUtcNow().Add(dueTime);
                return true;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                _dueAt = null;
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        internal void FireIfDue(DateTimeOffset now)
        {
            lock (_sync)
            {
                if (_disposed || _dueAt is not DateTimeOffset dueAt || dueAt > now)
                {
                    return;
                }

                _dueAt = _period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero
                    ? null
                    : now.Add(_period);
            }

            _callback(_state);
        }
    }
}
