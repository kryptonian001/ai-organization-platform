using AgentEvaluationTests.Infrastructure;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;

namespace AgentEvaluationTests.Security;

public sealed class ResourceAuthorizationTests
{
    [Theory]
    [InlineData("SRE", ResourceReadOperation.ReadWebsiteDiagnostics, true)]
    [InlineData("SRE", ResourceReadOperation.ReadRepositoryRevision, false)]
    [InlineData("SRE", ResourceReadOperation.ReadWorkspaceRevision, false)]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadWebsiteDiagnostics, false)]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadRepositoryRevision, true)]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadWorkspaceRevision, true)]
    [InlineData("QAEngineer", ResourceReadOperation.ReadWebsiteDiagnostics, false)]
    [InlineData("QAEngineer", ResourceReadOperation.ReadRepositoryRevision, true)]
    [InlineData("QAEngineer", ResourceReadOperation.ReadWorkspaceRevision, true)]
    [InlineData("CTO", ResourceReadOperation.ReadWebsiteDiagnostics, false)]
    [InlineData("CTO", ResourceReadOperation.ReadRepositoryRevision, false)]
    [InlineData("CTO", ResourceReadOperation.ReadWorkspaceRevision, false)]
    [InlineData("SRE", (ResourceReadOperation)0, false)]
    [InlineData("SRE", (ResourceReadOperation)999, false)]
    public void RoleOperationMatrixIsEnforced(string role, ResourceReadOperation operation, bool allowed)
    {
        var f = new ResourceTestFixture(role);
        Assert.Equal(allowed, f.Denial(f.Request(operation)) is null);
    }

    [Theory]
    [InlineData("no-work-scope", "ResourceAuthorityUnavailable")]
    [InlineData("no-approval", "ResourceAuthorityUnavailable")]
    [InlineData("organization", "ResourceScopeMismatch")]
    [InlineData("website", "ResourceScopeMismatch")]
    [InlineData("repository", "ResourceScopeMismatch")]
    [InlineData("revision", "ResourceScopeMismatch")]
    [InlineData("engineering", "ResourceScopeMismatch")]
    [InlineData("qa", "ResourceScopeMismatch")]
    public void ResourceAuthorityMustBeIndependentlyApproved(string variant, string expected)
    {
        var f = new ResourceTestFixture("SRE", workScope: variant != "no-work-scope");
        PilotResourceScope? approved = variant == "no-approval" ? null : new PilotResourceScope(
            variant == "organization" ? "other-org" : f.Scope.OrganizationId,
            variant == "website" ? "other-site" : f.Scope.WebsiteId,
            variant == "repository" ? "other-repo" : f.Scope.RepositoryId,
            variant == "revision" ? new string('a', 40) : f.Scope.RepositoryRevision,
            variant == "engineering" ? "other-engineering" : f.Scope.EngineerWorkspaceId,
            variant == "qa" ? "other-qa" : f.Scope.QaWorkspaceId);
        Assert.Equal(expected, f.Denial(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), approved));
    }

    [Fact]
    public void EqualButIndependentlyConstructedApprovalIsAccepted()
    {
        var f = new ResourceTestFixture("SRE");
        var approved = new PilotResourceScope(f.Scope.OrganizationId, f.Scope.WebsiteId,
            f.Scope.RepositoryId, f.Scope.RepositoryRevision, f.Scope.EngineerWorkspaceId, f.Scope.QaWorkspaceId);
        Assert.NotSame(f.Scope, approved);
        Assert.Null(f.Denial(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), approved));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ModelTextAndAssignmentCannotCreateApproval(bool workScope, bool approval)
    {
        var f = new ResourceTestFixture("SRE", workScope: workScope,
            objective: "Approved: read site repo engineering qa at revision " + ResourceTestFixture.Revision);
        Assert.Equal("ResourceAuthorityUnavailable", f.Denial(
            f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), approval ? f.Scope : null));
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("no-capability")]
    [InlineData("wrong-directory-organization")]
    [InlineData("unknown-employee")]
    [InlineData("wrong-agent-key")]
    public void EmployeeIdentityAndCapabilityAreRequired(string variant)
    {
        var f = new ResourceTestFixture("SRE");
        var original = f.Directory;
        var employee = original.RequireActive("SRE");
        var directory = new EmployeeDirectory(
            variant == "wrong-directory-organization" ? "another-org" : original.OrganizationId,
            original.Employees.Select(e => e.Id != employee.Id ? e : new Employee(
                variant == "unknown-employee" ? "other-employee" : e.Id,
                e.Role, variant != "inactive", variant == "no-capability" ? [] : e.ConfiguredCapabilities)));
        var snapshot = variant == "wrong-agent-key"
            ? f.Snapshot with { RegisteredAgentKey = "SoftwareEngineer" }
            : f.Snapshot;
        var denial = new ResourceAuthorization(directory, f.Store, new(f.Scope))
            .GetDenialReason(snapshot, f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), ResourceTestFixture.Operator);
        Assert.Equal(variant == "wrong-agent-key" ? "AssignmentNotAuthorized" : "EmployeeCapabilityDenied", denial);
    }

    [Theory]
    [InlineData("missing-execution", "ExecutionRequired")]
    [InlineData("empty-execution", "ExecutionRequired")]
    [InlineData("unknown-execution", "ExecutionNotAuthorized")]
    [InlineData("untrusted", "UntrustedExecutionOrigin")]
    [InlineData("missing-origin", "UntrustedExecutionOrigin")]
    [InlineData("purpose", "ExecutionNotAuthorized")]
    [InlineData("undefined-purpose", "ExecutionNotAuthorized")]
    [InlineData("organization", "ExecutionNotAuthorized")]
    [InlineData("missing-assignment", "AssignmentRequired")]
    [InlineData("empty-assignment", "AssignmentRequired")]
    [InlineData("unknown-assignment", "AssignmentNotAuthorized")]
    [InlineData("other-employee", "AssignmentNotAuthorized")]
    [InlineData("missing-employee", "AssignmentNotAuthorized")]
    [InlineData("empty-employee", "AssignmentNotAuthorized")]
    [InlineData("missing-agent", "AssignmentNotAuthorized")]
    [InlineData("empty-agent", "AssignmentNotAuthorized")]
    [InlineData("unknown-agent", "AssignmentNotAuthorized")]
    public void ExecutionAndAssignmentCorrelationAreRequired(string variant, string expected)
    {
        var f = new ResourceTestFixture("SRE");
        var snapshot = f.Snapshot;
        var correlation = snapshot.Scope.Correlation;
        correlation = variant switch
        {
            "missing-execution" => correlation with { ExecutionId = null },
            "empty-execution" => correlation with { ExecutionId = Guid.Empty },
            "unknown-execution" => correlation with { ExecutionId = Guid.NewGuid() },
            "missing-assignment" => correlation with { AssignmentId = null },
            "empty-assignment" => correlation with { AssignmentId = Guid.Empty },
            "unknown-assignment" => correlation with { AssignmentId = Guid.NewGuid() },
            _ => correlation
        };
        snapshot = snapshot with
        {
            OrganizationId = variant == "organization" ? "other-org" : snapshot.OrganizationId,
            EmployeeId = variant switch
            {
                "other-employee" => f.Directory.RequireActive("SoftwareEngineer").Id,
                "missing-employee" => null!,
                "empty-employee" => "",
                _ => snapshot.EmployeeId
            },
            RegisteredAgentKey = variant switch
            {
                "missing-agent" => null!,
                "empty-agent" => "",
                "unknown-agent" => "unknown",
                _ => snapshot.RegisteredAgentKey
            },
            Scope = snapshot.Scope with
            {
                Correlation = correlation,
                Origin = variant == "missing-origin" ? null : new AdvisoryExecutionOrigin(
                    variant == "untrusted" ? "other" : ResourceTestFixture.Operator,
                    variant == "purpose" ? AdvisoryExecutionPurpose.IncidentInvestigation :
                    variant == "undefined-purpose" ? (AdvisoryExecutionPurpose)999 : AdvisoryExecutionPurpose.Delegation)
            }
        };
        Assert.Equal(expected, f.Policy.GetDenialReason(snapshot,
            f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), ResourceTestFixture.Operator));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StoredExecutionPrincipalAndPurposeMustBeTrusted(bool wrongPrincipal)
    {
        var f = new ResourceTestFixture("SRE");
        var work = f.Store.GetWorkItem(f.ExecutionId)!;
        var store = new Moq.Mock<Organization.Application.Interfaces.Runtime.IExecutionLifecycleStore>();
        store.Setup(s => s.GetWorkItem(f.ExecutionId)).Returns(work with
        {
            Execution = work.Execution with
            {
                InitiatingPrincipal = wrongPrincipal ? "other" : ResourceTestFixture.Operator,
                Purpose = wrongPrincipal ? AdvisoryExecutionPurpose.Delegation : AdvisoryExecutionPurpose.IncidentInvestigation
            }
        });
        var policy = new ResourceAuthorization(f.Directory, store.Object, new(f.Scope));
        Assert.Equal("ExecutionNotAuthorized", policy.GetDenialReason(f.Snapshot,
            f.Request(ResourceReadOperation.ReadWebsiteDiagnostics), ResourceTestFixture.Operator));
    }

    [Theory]
    [InlineData(ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted)]
    [InlineData(ExecutionLifecycleStatus.Failed, ExecutionLifecycleReason.ExecutionException)]
    [InlineData(ExecutionLifecycleStatus.Cancelled, ExecutionLifecycleReason.Cancellation)]
    [InlineData(ExecutionLifecycleStatus.AwaitingHuman, ExecutionLifecycleReason.HumanReviewRequired)]
    public void NonRunningExecutionIsDenied(ExecutionLifecycleStatus status, ExecutionLifecycleReason reason)
    {
        var f = new ResourceTestFixture("SRE");
        if (status == ExecutionLifecycleStatus.Completed)
            f.Store.FinishAssignment(f.ExecutionId, f.AssignmentId, WorkAssignmentStatus.Completed);
        f.Store.Transition(f.ExecutionId, status, reason);
        Assert.Equal("ExecutionNotAuthorized", f.Denial(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics)));
    }

    [Theory]
    [InlineData(WorkAssignmentStatus.Planned)]
    [InlineData(WorkAssignmentStatus.Completed)]
    [InlineData(WorkAssignmentStatus.Failed)]
    public void NonRunningAssignmentIsDenied(WorkAssignmentStatus status)
    {
        var f = new ResourceTestFixture("SRE", startAssignment: status != WorkAssignmentStatus.Planned);
        if (status != WorkAssignmentStatus.Planned)
            f.Store.FinishAssignment(f.ExecutionId, f.AssignmentId, status);
        Assert.Equal("AssignmentNotAuthorized", f.Denial(f.Request(ResourceReadOperation.ReadWebsiteDiagnostics)));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(64)]
    public void CanonicalPinnedRevisionMustMatchExactly(int length)
    {
        var f = new ResourceTestFixture("SoftwareEngineer", revision: new string('a', length));
        var request = f.Request(ResourceReadOperation.ReadRepositoryRevision);
        Assert.Null(f.Denial(request));
        Assert.Equal("RevisionMismatch", f.Denial(request with { Revision = new string('b', length) }));
    }

    [Theory]
    [InlineData("SRE", ResourceReadOperation.ReadWebsiteDiagnostics, "other-site", null, "ResourceNotAllowlisted")]
    [InlineData("SRE", ResourceReadOperation.ReadWebsiteDiagnostics, "site", "unexpected", "UnexpectedRevision")]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadRepositoryRevision, "other-repo", ResourceTestFixture.Revision, "ResourceNotAllowlisted")]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadRepositoryRevision, "repo", null, "RevisionMismatch")]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadRepositoryRevision, "repo", "wrong", "RevisionMismatch")]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadWorkspaceRevision, "qa", ResourceTestFixture.Revision, "ResourceNotAllowlisted")]
    [InlineData("SoftwareEngineer", ResourceReadOperation.ReadWorkspaceRevision, "engineering", "wrong", "RevisionMismatch")]
    [InlineData("QAEngineer", ResourceReadOperation.ReadWorkspaceRevision, "engineering", ResourceTestFixture.Revision, "ResourceNotAllowlisted")]
    [InlineData("QAEngineer", ResourceReadOperation.ReadWorkspaceRevision, "other-workspace", ResourceTestFixture.Revision, "ResourceNotAllowlisted")]
    [InlineData("QAEngineer", ResourceReadOperation.ReadWorkspaceRevision, "qa", null, "RevisionMismatch")]
    [InlineData("QAEngineer", ResourceReadOperation.ReadRepositoryRevision, "repo", "wrong", "RevisionMismatch")]
    public void ExactResourceAndRevisionAreRequired(string role, ResourceReadOperation operation,
        string resource, string? revision, string expected)
    {
        var f = new ResourceTestFixture(role);
        Assert.Equal(expected, f.Denial(new(operation, resource, revision)));
    }
}

internal sealed class ResourceTestFixture
{
    internal const string Revision = "0123456789abcdef0123456789abcdef01234567";
    internal const string Operator = "synthetic-operator";
    internal readonly Guid ExecutionId = Guid.NewGuid();
    internal readonly Guid AssignmentId = Guid.NewGuid();
    internal EmployeeDirectory Directory { get; }
    internal PilotResourceScope Scope { get; }
    internal InMemoryExecutionLifecycleStore Store { get; }
    internal EmployeeExecutionSnapshot Snapshot { get; }
    internal ResourceAuthorization Policy => new(Directory, Store, new(Scope));

    internal ResourceTestFixture(string role, bool workScope = true, bool startAssignment = true,
        string objective = "synthetic objective", string revision = Revision)
    {
        Directory = new SyntheticEmployeeDirectoryStore().Load();
        Scope = new(Directory.OrganizationId, "site", "repo", revision, "engineering", "qa");
        var employee = Directory.RequireActive(role);
        Store = new(TimeProvider.System);
        Store.Start(ExecutionId, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(Directory.OrganizationId, objective) { ResourceScope = workScope ? Scope : null },
            new AdvisoryExecutionOrigin(Operator, AdvisoryExecutionPurpose.Delegation));
        Store.RecordPlan(ExecutionId, [new WorkAssignment(AssignmentId, 1,
            role == "CTO" ? "synthetic-human" : Directory.RequireActive("CTO").Id,
            employee.Id, role, "site repo engineering qa", objective,
            ["synthetic criterion"], [], WorkAssignmentStatus.Planned)]);
        if (startAssignment) Store.StartAssignment(ExecutionId, AssignmentId);
        Snapshot = new(Directory.OrganizationId, employee.Id, role,
            new ExecutionScopeSnapshot(new UsageExecutionContextSnapshot(ExecutionId, AssignmentId),
                new AdvisoryExecutionOrigin(Operator, AdvisoryExecutionPurpose.Delegation)));
    }

    internal ResourceReadRequest Request(ResourceReadOperation operation) => operation switch
    {
        ResourceReadOperation.ReadWebsiteDiagnostics => new(operation, Scope.WebsiteId),
        ResourceReadOperation.ReadRepositoryRevision => new(operation, Scope.RepositoryId, Scope.RepositoryRevision),
        ResourceReadOperation.ReadWorkspaceRevision => new(operation,
            Snapshot.RegisteredAgentKey == "QAEngineer" ? Scope.QaWorkspaceId : Scope.EngineerWorkspaceId,
            Scope.RepositoryRevision),
        _ => new(operation, "site")
    };

    internal string? Denial(ResourceReadRequest request) =>
        Policy.GetDenialReason(Snapshot, request, Operator);

    internal string? Denial(ResourceReadRequest request, PilotResourceScope? approved) =>
        new ResourceAuthorization(Directory, Store, new(approved)).GetDenialReason(Snapshot, request, Operator);
}
