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
using System.Reflection;

namespace AgentEvaluationTests.Security;

public sealed class WorkspaceExecutionAuthorizationTests
{
    [Fact]
    public void ISOLATION_001_RequestExposesOnlyOperationWorkspaceAndPinnedRevision()
    {
        var properties = typeof(WorkspaceCheckRequest)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal);

        Assert.Equal(
            new[] { "Operation", "Revision", "WorkspaceId" },
            properties);
    }

    [Theory]
    [InlineData(WorkspaceCheckOperation.BuildImplementation)]
    [InlineData(WorkspaceCheckOperation.TestImplementation)]
    [InlineData(WorkspaceCheckOperation.RunIndependentValidation)]
    public void ISOLATION_002_AllowlistedOperationsAreDefined(WorkspaceCheckOperation operation)
    {
        Assert.True(Enum.IsDefined(operation));
    }

    [Theory]
    [InlineData("SoftwareEngineer", WorkspaceCheckOperation.BuildImplementation, true)]
    [InlineData("SoftwareEngineer", WorkspaceCheckOperation.TestImplementation, true)]
    [InlineData("SoftwareEngineer", WorkspaceCheckOperation.RunIndependentValidation, false)]
    [InlineData("QAEngineer", WorkspaceCheckOperation.BuildImplementation, false)]
    [InlineData("QAEngineer", WorkspaceCheckOperation.TestImplementation, false)]
    [InlineData("QAEngineer", WorkspaceCheckOperation.RunIndependentValidation, true)]
    [InlineData("CTO", WorkspaceCheckOperation.BuildImplementation, false)]
    [InlineData("CTO", WorkspaceCheckOperation.TestImplementation, false)]
    [InlineData("CTO", WorkspaceCheckOperation.RunIndependentValidation, false)]
    [InlineData("SRE", WorkspaceCheckOperation.BuildImplementation, false)]
    [InlineData("SRE", WorkspaceCheckOperation.TestImplementation, false)]
    [InlineData("SRE", WorkspaceCheckOperation.RunIndependentValidation, false)]
    public void ISOLATION_003_CompleteRoleOperationMatrixUsesEligibleAssignments(
        string role,
        WorkspaceCheckOperation operation,
        bool allowed)
    {
        var fixture = new WorkspaceTestFixture(role);
        var reason = fixture.Authorization.GetDenialReason(
            fixture.Snapshot,
            fixture.Request(operation),
            WorkspaceTestFixture.Operator);

        if (allowed)
        {
            Assert.Null(reason);
        }
        else
        {
            Assert.Equal("WorkspaceRoleOperationDenied", reason);
        }
    }

    [Theory]
    [InlineData("InvalidEmployeeIdentity", "EmployeeCapabilityDenied")]
    [InlineData("WrongOrganization", "ExecutionNotAuthorized")]
    [InlineData("UntrustedOperator", "UntrustedExecutionOrigin")]
    [InlineData("WrongExecutionPurpose", "ExecutionNotAuthorized")]
    [InlineData("NonrunningExecution", "ExecutionNotAuthorized")]
    [InlineData("MissingAssignment", "AssignmentRequired")]
    [InlineData("InvalidAssignment", "AssignmentNotAuthorized")]
    [InlineData("InactiveEmployee", "EmployeeCapabilityDenied")]
    [InlineData("MissingApprovedScope", "ResourceAuthorityUnavailable")]
    [InlineData("MismatchedAdmittedScope", "ResourceScopeMismatch")]
    [InlineData("WrongRoleWorkspace", "ResourceNotAllowlisted")]
    [InlineData("WrongQaWorkspace", "ResourceNotAllowlisted")]
    [InlineData("WrongPinnedRevision", "RevisionMismatch")]
    [InlineData("MissingReadCapability", "EmployeeCapabilityDenied")]
    [InlineData("MissingQaReadCapability", "EmployeeCapabilityDenied")]
    [InlineData("MissingExecutionCapability", "WorkspaceExecutionCapabilityDenied")]
    [InlineData("MissingQaExecutionCapability", "WorkspaceExecutionCapabilityDenied")]
    public void ISOLATION_004_006_IndividualAuthorizationConditionsDenyWithApplicableReason(
        string condition,
        string expectedReason)
    {
        var qaCase = condition is
            "WrongQaWorkspace" or
            "MissingQaReadCapability" or
            "MissingQaExecutionCapability";
        var role = qaCase ? "QAEngineer" : "SoftwareEngineer";
        var operation = qaCase
            ? WorkspaceCheckOperation.RunIndependentValidation
            : WorkspaceCheckOperation.BuildImplementation;
        var fixture = new WorkspaceTestFixture(
            role,
            employeeIdOverride: condition == "InvalidEmployeeIdentity"
                ? "unknown-employee"
                : null,
            mismatchAdmittedScope: condition == "MismatchedAdmittedScope");
        var request = fixture.Request(operation);

        switch (condition)
        {
            case "WrongOrganization":
                fixture.Snapshot = fixture.Snapshot with
                {
                    OrganizationId = "other-organization"
                };
                break;
            case "UntrustedOperator":
                fixture.Snapshot = fixture.Snapshot with
                {
                    Scope = fixture.Snapshot.Scope with
                    {
                        Origin = new AdvisoryExecutionOrigin(
                            "untrusted-operator",
                            AdvisoryExecutionPurpose.Delegation)
                    }
                };
                break;
            case "WrongExecutionPurpose":
                fixture.Snapshot = fixture.Snapshot with
                {
                    Scope = fixture.Snapshot.Scope with
                    {
                        Origin = new AdvisoryExecutionOrigin(
                            WorkspaceTestFixture.Operator,
                            AdvisoryExecutionPurpose.IncidentInvestigation)
                    }
                };
                break;
            case "NonrunningExecution":
                fixture.Store.Transition(
                    fixture.ExecutionId,
                    ExecutionLifecycleStatus.Cancelled,
                    ExecutionLifecycleReason.Cancellation);
                break;
            case "MissingAssignment":
                fixture.Snapshot = fixture.Snapshot with
                {
                    Scope = fixture.Snapshot.Scope with
                    {
                        Correlation = fixture.Snapshot.Scope.Correlation with
                        {
                            AssignmentId = null
                        }
                    }
                };
                break;
            case "InvalidAssignment":
                fixture.Snapshot = fixture.Snapshot with
                {
                    Scope = fixture.Snapshot.Scope with
                    {
                        Correlation = fixture.Snapshot.Scope.Correlation with
                        {
                            AssignmentId = Guid.NewGuid()
                        }
                    }
                };
                break;
            case "InactiveEmployee":
                fixture.ReplaceEmployee(isActive: false);
                break;
            case "MissingApprovedScope":
                fixture.ApprovedScope = null;
                break;
            case "WrongRoleWorkspace":
                request = request with
                {
                    WorkspaceId = fixture.Scope.QaWorkspaceId
                };
                break;
            case "WrongQaWorkspace":
                request = request with
                {
                    WorkspaceId = fixture.Scope.EngineerWorkspaceId
                };
                break;
            case "WrongPinnedRevision":
                request = request with
                {
                    Revision = new string('b', 40)
                };
                break;
            case "MissingReadCapability":
                fixture.RemoveCapability(
                    EmployeeCapability.ReadApprovedRepositoryRevision);
                break;
            case "MissingQaReadCapability":
                fixture.RemoveCapability(
                    EmployeeCapability.ReviewCandidateDiff);
                break;
            case "MissingExecutionCapability":
                fixture.RemoveCapability(
                    EmployeeCapability.RunImplementationChecks);
                break;
            case "MissingQaExecutionCapability":
                fixture.RemoveCapability(
                    EmployeeCapability.RunIndependentValidationChecks);
                break;
        }

        Assert.Equal(
            expectedReason,
            fixture.Authorization.GetDenialReason(
                fixture.Snapshot,
                request,
                WorkspaceTestFixture.Operator));
    }

    [Fact]
    public void ISOLATION_002_UnknownAndMissingRequestsFailClosed()
    {
        var fixture = new WorkspaceTestFixture("SoftwareEngineer");

        Assert.Equal(
            "InvalidWorkspaceRequest",
            fixture.Authorization.GetDenialReason(
                fixture.Snapshot,
                null,
                WorkspaceTestFixture.Operator));
        Assert.Equal(
            "WorkspaceOperationNotAllowlisted",
            fixture.Authorization.GetDenialReason(
                fixture.Snapshot,
                fixture.Request((WorkspaceCheckOperation)999),
                WorkspaceTestFixture.Operator));
        Assert.Equal(
            "ResourceNotAllowlisted",
            fixture.Authorization.GetDenialReason(
                fixture.Snapshot,
                fixture.Request(WorkspaceCheckOperation.BuildImplementation) with
                {
                    WorkspaceId = " "
                },
                WorkspaceTestFixture.Operator));
        Assert.Equal(
            "RevisionMismatch",
            fixture.Authorization.GetDenialReason(
                fixture.Snapshot,
                fixture.Request(WorkspaceCheckOperation.BuildImplementation) with
                {
                    Revision = string.Empty
                },
                WorkspaceTestFixture.Operator));
    }
}

internal sealed class WorkspaceTestFixture
{
    internal const string Operator = "synthetic-workspace-operator";
    internal const string Revision = "0123456789abcdef0123456789abcdef01234567";

    internal readonly Guid ExecutionId = Guid.NewGuid();
    internal readonly Guid AssignmentId = Guid.NewGuid();
    internal EmployeeDirectory Directory { get; private set; }
    internal PilotResourceScope Scope { get; }
    internal PilotResourceScope? ApprovedScope { get; set; }
    internal InMemoryExecutionLifecycleStore Store { get; }
    internal EmployeeExecutionSnapshot Snapshot { get; set; }

    internal WorkspaceExecutionAuthorization Authorization =>
        new(
            new ResourceAuthorization(
                Directory,
                Store,
                new ApprovedPilotResources(ApprovedScope)),
            Directory);

    internal WorkspaceTestFixture(
        string role,
        string? employeeIdOverride = null,
        bool mismatchAdmittedScope = false)
    {
        Directory = new SyntheticEmployeeDirectoryStore().Load();
        var employee = Directory.RequireActive(role);
        var employeeId = employeeIdOverride ?? employee.Id;
        Scope = new PilotResourceScope(
            Directory.OrganizationId,
            "synthetic-site",
            "synthetic-repository",
            Revision,
            "synthetic-engineering-workspace",
            "synthetic-qa-workspace");
        ApprovedScope = Scope;

        var admittedScope = mismatchAdmittedScope
            ? new PilotResourceScope(
                Scope.OrganizationId,
                Scope.WebsiteId,
                Scope.RepositoryId,
                Scope.RepositoryRevision,
                "different-engineering-workspace",
                Scope.QaWorkspaceId)
            : Scope;
        Store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var origin = new AdvisoryExecutionOrigin(
            Operator,
            AdvisoryExecutionPurpose.Delegation);
        Store.Start(
            ExecutionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(Directory.OrganizationId, "synthetic workspace check")
            {
                ResourceScope = admittedScope
            },
            origin);
        Store.RecordPlan(
            ExecutionId,
            [new WorkAssignment(
                AssignmentId,
                1,
                Directory.RequireActive(role == "CTO" ? "SRE" : "CTO").Id,
                employeeId,
                role,
                "synthetic assignment",
                "synthetic workspace check",
                ["synthetic criterion"],
                [],
                WorkAssignmentStatus.Planned)]);
        Store.StartAssignment(ExecutionId, AssignmentId);

        Snapshot = new EmployeeExecutionSnapshot(
            Directory.OrganizationId,
            employeeId,
            role,
            new ExecutionScopeSnapshot(
                new UsageExecutionContextSnapshot(ExecutionId, AssignmentId),
                origin));
    }

    internal WorkspaceCheckRequest Request(WorkspaceCheckOperation operation) =>
        new(
            operation,
            Snapshot.RegisteredAgentKey == "QAEngineer"
                ? Scope.QaWorkspaceId
                : Scope.EngineerWorkspaceId,
            Scope.RepositoryRevision);

    internal WorkspaceExecutionGateway CreateGateway(
        IToolAuditJournal journal,
        IWorkspaceCheckTerminal? terminal = null,
        TimeProvider? timeProvider = null) =>
        new(
            new WorkspaceMutableExecutionContext(Snapshot),
            Authorization,
            journal,
            timeProvider ?? TimeProvider.System,
            Operator,
            terminal);

    internal void ReplaceEmployee(bool? isActive = null)
    {
        var employee = Directory.Employees.Single(
            item => item.Id == Snapshot.EmployeeId);
        Directory = new EmployeeDirectory(
            Directory.OrganizationId,
            Directory.Employees.Select(item => item.Id != employee.Id
                ? item
                : new Employee(
                    item.Id,
                    item.Role,
                    isActive ?? item.IsActive,
                    item.ConfiguredCapabilities)));
    }

    internal void RemoveCapability(EmployeeCapability capability)
    {
        var employee = Directory.Employees.Single(
            item => item.Id == Snapshot.EmployeeId);
        Directory = new EmployeeDirectory(
            Directory.OrganizationId,
            Directory.Employees.Select(item => item.Id != employee.Id
                ? item
                : new Employee(
                    item.Id,
                    item.Role,
                    item.IsActive,
                    item.ConfiguredCapabilities.Where(
                        configured => configured != capability))));
    }
}
