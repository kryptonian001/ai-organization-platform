using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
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

public sealed class ScopedRepositoryReadTerminalTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short")]
    [InlineData("synthetic token with spaces")]
    [InlineData("synthetic\ttoken_123456")]
    [InlineData("synthetic\ntoken_123456")]
    [InlineData("synthetic/token_123456")]
    [InlineData("synthetic+token_123456")]
    [InlineData("synthetic_token_\u00e9_123456")]
    public async Task InvalidCredentialsNeverReachProbe(string? value)
    {
        var f = new CredentialFixture { Credential = value };
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Terminal().ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Equal(1, f.SourceReads);
        Assert.Equal(0, f.ProbeCalls);
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(16, true)]
    [InlineData(512, true)]
    [InlineData(513, false)]
    public async Task CredentialLengthBoundariesAreEnforced(int length, bool valid)
    {
        var f = new CredentialFixture { Credential = new string('x', length) };
        if (valid)
            Assert.Equal("RepositoryRevisionFound", await f.Terminal().ReadAsync(f.Request, TestContext.Current.CancellationToken));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Terminal().ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Equal(1, f.SourceReads);
        Assert.Equal(valid ? 1 : 0, f.ProbeCalls);
    }

    [Theory]
    [InlineData("synthetic_ABC-123.abc")]
    [InlineData("0123456789ABCDEF")]
    public async Task ValidSyntheticFormatsAreAccepted(string value)
    {
        var f = new CredentialFixture { Credential = value };
        Assert.Equal("RepositoryRevisionFound", await f.Terminal().ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Equal(value, f.ProbeCredential);
        Assert.Equal(1, f.ProbeCalls);
    }

    [Theory]
    [InlineData("binding")]
    [InlineData("approval")]
    [InlineData("binding-mismatch")]
    [InlineData("organization")]
    [InlineData("website")]
    [InlineData("workspace")]
    [InlineData("undefined")]
    [InlineData("missing-revision")]
    [InlineData("wrong-revision")]
    [InlineData("wrong-resource")]
    public async Task ScopeAndOperationDenialsNeverReadOrProbe(string variant)
    {
        var f = new CredentialFixture();
        var request = variant switch
        {
            "website" => new(ResourceReadOperation.ReadWebsiteDiagnostics, f.Scope.WebsiteId),
            "workspace" => new(ResourceReadOperation.ReadWorkspaceRevision, f.Scope.EngineerWorkspaceId, f.Scope.RepositoryRevision),
            "undefined" => new((ResourceReadOperation)999, f.Scope.RepositoryId, f.Scope.RepositoryRevision),
            "missing-revision" => f.Request with { Revision = null },
            "wrong-revision" => f.Request with { Revision = new string('b', 40) },
            "wrong-resource" => f.Request with { ResourceId = "other-repository" },
            _ => f.Request
        };
        if (variant == "organization") f.Context.Snapshot = f.Context.Snapshot with { OrganizationId = "other-organization" };
        var approved = variant == "approval" ? null : f.Scope;
        var bound = variant == "binding" ? null : variant == "binding-mismatch"
            ? new PilotResourceScope(f.Scope.OrganizationId, f.Scope.WebsiteId, "other-repository", f.Scope.RepositoryRevision, f.Scope.EngineerWorkspaceId, f.Scope.QaWorkspaceId)
            : f.Scope;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Terminal(approved, bound).ReadAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal(0, f.SourceReads);
        Assert.Equal(0, f.ProbeCalls);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("no-capability")]
    [InlineData("identity")]
    [InlineData("origin")]
    [InlineData("missing-execution")]
    [InlineData("terminal-execution")]
    [InlineData("assignment")]
    public async Task ResourcePolicyDenialsNeverReadOrProbe(string variant)
    {
        var f = new CredentialFixture();
        var snapshot = f.Context.Snapshot;
        if (variant == "identity") snapshot = snapshot with { EmployeeId = "other-employee" };
        if (variant == "origin") snapshot = snapshot with { Scope = snapshot.Scope with { Origin = new AdvisoryExecutionOrigin("untrusted", AdvisoryExecutionPurpose.Delegation) } };
        if (variant == "missing-execution") snapshot = snapshot with { Scope = snapshot.Scope with { Correlation = snapshot.Scope.Correlation with { ExecutionId = null } } };
        f.Context.Snapshot = snapshot;
        if (variant == "terminal-execution") f.Store.Transition(f.ExecutionId, ExecutionLifecycleStatus.Cancelled, ExecutionLifecycleReason.Cancellation);
        if (variant == "assignment") f.Store.FinishAssignment(f.ExecutionId, f.AssignmentId, WorkAssignmentStatus.Completed);
        if (variant is "inactive" or "no-capability")
        {
            var employee = f.Directory.RequireActive("SoftwareEngineer");
            f.Directory = new EmployeeDirectory(f.Directory.OrganizationId, f.Directory.Employees.Select(e => e.Id != employee.Id ? e :
                new Employee(e.Id, e.Role, variant != "inactive", variant == "no-capability" ? [] : e.ConfiguredCapabilities)));
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Terminal().ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Equal(0, f.SourceReads);
        Assert.Equal(0, f.ProbeCalls);
    }

    [Fact]
    public async Task GatewayPolicyDenialDoesNotReachCredentialSourceOrProbe()
    {
        var f = new CredentialFixture();
        f.Context.Snapshot = f.Context.Snapshot with { EmployeeId = "other-employee" };
        var journal = new CredentialJournal();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Gateway(journal).ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Equal(0, f.SourceReads);
        Assert.Equal(0, f.ProbeCalls);
        Assert.Equal(ToolAuditOutcome.Denied, Assert.Single(journal.GetEntries()).Outcome);
    }

    [Theory]
    [InlineData(1, "RepositoryRevisionFound")]
    [InlineData(2, "RepositoryRevisionNotFound")]
    public async Task GatewayAndTerminalDeliverOnlyApprovedResults(int outcome, string expected)
    {
        var f = new CredentialFixture { Outcome = (RepositoryRevisionProbeOutcome)outcome };
        var journal = new CredentialJournal();
        f.OnProbe = () =>
        {
            var entry = Assert.Single(journal.GetEntries());
            Assert.Equal(ToolAuditOutcome.Authorized, entry.Outcome);
            Assert.Equal("PolicyAllowed", entry.Reason);
            Assert.Equal(f.Request.ResourceId, entry.ResourceId);
            Assert.Equal(f.ExecutionId, entry.ExecutionId);
            Assert.Equal(f.AssignmentId, entry.AssignmentId);
            Assert.Equal(ResourceAuthorization.PolicyVersion, entry.PolicyVersion);
        };
        var result = await f.Gateway(journal).ReadAsync(f.Request, TestContext.Current.CancellationToken);
        Assert.Equal(expected, result);
        Assert.Equal(1, f.SourceReads);
        Assert.Equal(1, f.ProbeCalls);
        Assert.Equal(f.Credential, f.ProbeCredential);
        Assert.Equal(f.Request, f.ProbeRequest);
        Assert.DoesNotContain(f.Credential!, JsonSerializer.Serialize(f.Request));
        Assert.DoesNotContain(f.Credential!, result);
        Assert.DoesNotContain(f.Credential!, JsonSerializer.Serialize(journal.GetEntries()));
        var entries = journal.GetEntries();
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed }, entries.Select(e => e.Outcome));
        Assert.NotEqual(Guid.Empty, entries[0].InvocationId);
        Assert.Equal(entries[0].InvocationId, entries[1].InvocationId);
        Assert.Equal("ReadCompleted", entries[1].Reason);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("probe")]
    [InlineData("outcome")]
    public async Task FailuresDoNotExposeCredentialOrInnerException(string failure)
    {
        var f = new CredentialFixture { Credential = "synthetic_credential_canary_98642" };
        var sourceCanary = "synthetic_source_exception_17349";
        var probeCanary = "synthetic_probe_exception_28560";
        if (failure == "source") f.SourceAction = () => throw new InvalidOperationException(sourceCanary, new Exception(f.Credential));
        if (failure == "probe") f.ProbeAction = (_, _, _) => throw new InvalidOperationException(probeCanary, new Exception(f.Credential));
        if (failure == "outcome") f.Outcome = (RepositoryRevisionProbeOutcome)999;
        var journal = new CredentialJournal();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Gateway(journal).ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(f.Credential!, error.ToString());
        Assert.DoesNotContain(sourceCanary, error.ToString());
        Assert.DoesNotContain(probeCanary, error.ToString());
        var auditJson = JsonSerializer.Serialize(journal.GetEntries());
        Assert.DoesNotContain(f.Credential!, auditJson);
        Assert.DoesNotContain(sourceCanary, auditJson);
        Assert.DoesNotContain(probeCanary, auditJson);
        Assert.Equal(1, f.SourceReads);
        Assert.Equal(failure == "source" ? 0 : 1, f.ProbeCalls);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed }, journal.GetEntries().Select(e => e.Outcome));
    }

    [Fact]
    public async Task PreCancellationPreventsReadsAndDispatch()
    {
        var f = new CredentialFixture();
        var journal = new CredentialJournal();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Gateway(journal).ReadAsync(f.Request, cts.Token));
        Assert.Equal(0, f.SourceReads);
        Assert.Equal(0, f.ProbeCalls);
        Assert.Equal(ToolAuditOutcome.Cancelled, Assert.Single(journal.GetEntries()).Outcome);
    }

    [Theory]
    [InlineData("context")]
    [InlineData("assignment")]
    public async Task AuthorityInvalidatedAfterCredentialRetrievalPreventsProbe(string change)
    {
        var f = new CredentialFixture();
        f.SourceAction = () =>
        {
            if (change == "context") f.Context.Snapshot = f.Context.Snapshot with { EmployeeId = "different" };
            else f.Store.FinishAssignment(f.ExecutionId, f.AssignmentId, WorkAssignmentStatus.Completed);
            return f.Credential;
        };
        var journal = new CredentialJournal();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Gateway(journal).ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Equal(1, f.SourceReads);
        Assert.Equal(0, f.ProbeCalls);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Failed }, journal.GetEntries().Select(e => e.Outcome));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationOrInvalidatedExecutionDuringProbePreventsResult(bool cancel)
    {
        var f = new CredentialFixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.ProbeAction = async (_, _, token) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return RepositoryRevisionProbeOutcome.Found;
        };
        var journal = new CredentialJournal();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var operation = f.Gateway(journal).ReadAsync(f.Request, cts.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);
            if (cancel) cts.Cancel();
            else f.Store.Transition(f.ExecutionId, ExecutionLifecycleStatus.Cancelled, ExecutionLifecycleReason.Cancellation);
            release.TrySetResult();
            if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            else await Assert.ThrowsAsync<InvalidOperationException>(() => operation.WaitAsync(TimeSpan.FromSeconds(5), cts.Token));
            Assert.Equal(1, f.SourceReads);
            Assert.Equal(1, f.ProbeCalls);
            Assert.Equal(new[] { ToolAuditOutcome.Authorized, cancel ? ToolAuditOutcome.Cancelled : ToolAuditOutcome.Failed }, journal.GetEntries().Select(e => e.Outcome));
        }
        finally { release.TrySetResult(); cts.Cancel(); }
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task AuditAppendFailurePreventsDispatchOrDelivery(int failingAppend, int expectedCalls)
    {
        var f = new CredentialFixture();
        var journal = new CredentialJournal { FailOnCall = failingAppend };
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Gateway(journal).ReadAsync(f.Request, TestContext.Current.CancellationToken));
        Assert.Equal(expectedCalls, f.SourceReads);
        Assert.Equal(expectedCalls, f.ProbeCalls);
        Assert.DoesNotContain(journal.GetEntries(), entry => entry.Outcome == ToolAuditOutcome.Completed);
    }
}

internal sealed class CredentialFixture : IRepositoryReadCredentialSource, IRepositoryRevisionProbe
{
    internal readonly Guid ExecutionId = Guid.NewGuid();
    internal readonly Guid AssignmentId = Guid.NewGuid();
    internal EmployeeDirectory Directory { get; set; }
    internal PilotResourceScope Scope { get; }
    internal InMemoryExecutionLifecycleStore Store { get; }
    internal CredentialContext Context { get; }
    internal ResourceReadRequest Request => new(ResourceReadOperation.ReadRepositoryRevision, Scope.RepositoryId, Scope.RepositoryRevision);
    internal string? Credential { get; set; } = "synthetic_credential_canary_75319";
    internal int SourceReads { get; private set; }
    internal int ProbeCalls { get; private set; }
    internal string? ProbeCredential { get; private set; }
    internal ResourceReadRequest? ProbeRequest { get; private set; }
    internal RepositoryRevisionProbeOutcome Outcome { get; set; } = RepositoryRevisionProbeOutcome.Found;
    internal Func<string?>? SourceAction { get; set; }
    internal Func<ResourceReadRequest, string, CancellationToken, Task<RepositoryRevisionProbeOutcome>>? ProbeAction { get; set; }
    internal Action? OnProbe { get; set; }

    internal CredentialFixture()
    {
        Directory = new SyntheticEmployeeDirectoryStore().Load();
        Scope = new(Directory.OrganizationId, "site", "repo", ResourceTestFixture.Revision, "engineering", "qa");
        var employee = Directory.RequireActive("SoftwareEngineer");
        var origin = new AdvisoryExecutionOrigin(LocalOperatorAuthenticationHandler.OperatorSubject, AdvisoryExecutionPurpose.Delegation);
        Store = new(TimeProvider.System);
        Store.Start(ExecutionId, AdvisoryExecutionPurpose.Delegation, new WorkItemSeed(Directory.OrganizationId, "synthetic") { ResourceScope = Scope }, origin);
        Store.RecordPlan(ExecutionId, [new WorkAssignment(AssignmentId, 1, Directory.RequireActive("CTO").Id,
            employee.Id, employee.AgentKey, "synthetic", "synthetic", ["synthetic"], [], WorkAssignmentStatus.Planned)]);
        Store.StartAssignment(ExecutionId, AssignmentId);
        Context = new(new EmployeeExecutionSnapshot(Directory.OrganizationId, employee.Id, employee.AgentKey,
            new ExecutionScopeSnapshot(new UsageExecutionContextSnapshot(ExecutionId, AssignmentId), origin)));
    }

    internal ResourceAuthorization Policy(PilotResourceScope? approved) => new(Directory, Store, new(approved));
    internal ScopedRepositoryReadTerminal Terminal() => Terminal(Scope, Scope);
    internal ScopedRepositoryReadTerminal Terminal(PilotResourceScope? approved, PilotResourceScope? binding) =>
        new(Context, Policy(approved), new(approved), binding is null ? null : new(binding), this, this);
    internal ResourceReadGateway Gateway(CredentialJournal journal) =>
        new(Context, Policy(Scope), journal, TimeProvider.System, LocalOperatorAuthenticationHandler.OperatorSubject, Terminal());

    public string? ReadCredential()
    {
        SourceReads++;
        return SourceAction is null ? Credential : SourceAction();
    }

    public Task<RepositoryRevisionProbeOutcome> ProbeAsync(ResourceReadRequest request, string credential, CancellationToken cancellationToken)
    {
        ProbeCalls++;
        ProbeCredential = credential;
        ProbeRequest = request;
        OnProbe?.Invoke();
        return ProbeAction is null ? Task.FromResult(Outcome) : ProbeAction(request, credential, cancellationToken);
    }
}

internal sealed class CredentialContext(EmployeeExecutionSnapshot snapshot) : IEmployeeExecutionContext
{
    internal EmployeeExecutionSnapshot Snapshot { get; set; } = snapshot;
    public EmployeeExecutionSnapshot Capture() => Snapshot;
}

internal sealed class CredentialJournal : IToolAuditJournal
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
