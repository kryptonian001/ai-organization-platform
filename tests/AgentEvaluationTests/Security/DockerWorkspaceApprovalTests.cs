using System.Reflection;
using Organization.Application.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Infrastructure.Security;

namespace AgentEvaluationTests.Security;

public sealed class DockerWorkspaceApprovalTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string EmployeeId = "synthetic-employee-software";
    private const string WorkspaceId = "synthetic-engineering-workspace";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private const string ImageId = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void ImmutableImageIdentifierAndExactBindingAreAccepted()
    {
        var plan = CreatePlan(WorkspaceCheckOperation.BuildImplementation);
        var approval = CreateApproval();

        Assert.True(approval.IsValid());
        Assert.True(approval.Matches(plan));
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("repo:latest")]
    [InlineData("sha256:ABCDEF")]
    [InlineData("sha256:1234")]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    public void MutableOrMalformedImageIdentifiersAreDenied(string imageId)
    {
        var approval = CreateApproval(imageId);

        Assert.False(approval.IsValid());
        Assert.False(approval.Matches(CreatePlan(WorkspaceCheckOperation.BuildImplementation)));
    }

    [Theory]
    [InlineData("", EmployeeId, WorkspaceId, Revision)]
    [InlineData(OrganizationId, "", WorkspaceId, Revision)]
    [InlineData(OrganizationId, EmployeeId, "", Revision)]
    [InlineData(OrganizationId, EmployeeId, WorkspaceId, "")]
    public void EmptyRequiredIdentityFieldsAreDenied(
        string organizationId,
        string employeeId,
        string workspaceId,
        string revision)
    {
        var approval = new DockerWorkspaceApproval(
            organizationId,
            employeeId,
            workspaceId,
            revision,
            WorkspaceCheckOperation.BuildImplementation,
            ImageId);

        Assert.False(approval.IsValid());
    }

    [Fact]
    public void UndefinedWorkspaceOperationIsDenied()
    {
        var undefined = (WorkspaceCheckOperation)987654;
        Assert.False(Enum.IsDefined(undefined));

        var request = new WorkspaceCheckRequest(
            undefined,
            WorkspaceId,
            Revision);
        var constructor = typeof(WorkspaceCheckPlan).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Guid), typeof(EmployeeExecutionSnapshot), typeof(WorkspaceCheckRequest)],
            modifiers: null);
        Assert.NotNull(constructor);
        Assert.Throws<TargetInvocationException>(() => constructor.Invoke(
            [Guid.Parse("c1000000-0000-0000-0000-000000000001"), CreateEmployee(), request]));

        var approval = CreateApproval();
        Assert.False(approval.IsValid() && Enum.IsDefined(undefined));
    }

    [Theory]
    [InlineData("Organization")]
    [InlineData("Employee")]
    [InlineData("Workspace")]
    [InlineData("Revision")]
    [InlineData("Operation")]
    [InlineData("Invocation")]
    public void IndividualBindingMismatchIsDeniedIndependently(string mismatch)
    {
        var operation = mismatch == "Operation"
            ? WorkspaceCheckOperation.TestImplementation
            : WorkspaceCheckOperation.BuildImplementation;
        var plan = CreatePlan(operation);
        var approval = mismatch switch
        {
            "Organization" => CreateApproval(organizationId: "other-organization"),
            "Employee" => CreateApproval(employeeId: "other-employee"),
            "Workspace" => CreateApproval(workspaceId: "other-workspace"),
            "Revision" => CreateApproval(revision: new string('b', 40)),
            "Operation" => CreateApproval(operation: WorkspaceCheckOperation.RunIndependentValidation),
            "Invocation" => CreateApproval(),
            _ => throw new ArgumentOutOfRangeException(nameof(mismatch))
        };

        if (mismatch == "Invocation")
        {
            plan = CreatePlan(operation, Guid.Empty);
        }

        Assert.False(approval.Matches(plan));
    }

    [Fact]
    public async Task EmptyInvocationIdentityAndDeniedPlansDispatchZeroDockerCommands()
    {
        var runner = new CountingDockerRunner();
        var terminal = new DockerWorkspaceTerminal(CreateApproval(), runner);
        var plan = CreatePlan(WorkspaceCheckOperation.BuildImplementation, Guid.Empty);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            terminal.ExecuteAsync(plan, TestContext.Current.CancellationToken));
        Assert.Equal(0, runner.CallCount);

        var mismatched = new DockerWorkspaceTerminal(
            CreateApproval(workspaceId: "other-workspace"),
            runner);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            mismatched.ExecuteAsync(
                CreatePlan(WorkspaceCheckOperation.BuildImplementation),
                TestContext.Current.CancellationToken));
        Assert.Equal(0, runner.CallCount);
    }

    private static DockerWorkspaceApproval CreateApproval(
        string imageId = ImageId,
        string organizationId = OrganizationId,
        string employeeId = EmployeeId,
        string workspaceId = WorkspaceId,
        string revision = Revision,
        WorkspaceCheckOperation operation = WorkspaceCheckOperation.BuildImplementation) =>
        new(organizationId, employeeId, workspaceId, revision, operation, imageId);

    private static EmployeeExecutionSnapshot CreateEmployee() =>
        new(
            OrganizationId,
            EmployeeId,
            "synthetic-agent-software",
            new ExecutionScopeSnapshot(
                new UsageExecutionContextSnapshot(
                    Guid.Parse("c2000000-0000-0000-0000-000000000001"),
                    Guid.Parse("c3000000-0000-0000-0000-000000000001")),
                new AdvisoryExecutionOrigin(
                    "synthetic-operator",
                    AdvisoryExecutionPurpose.Delegation)));

    private static WorkspaceCheckPlan CreatePlan(
        WorkspaceCheckOperation operation,
        Guid? invocationId = null) =>
        CreatePlanInternal(
            invocationId ?? Guid.Parse("c4000000-0000-0000-0000-000000000001"),
            CreateEmployee(),
            new WorkspaceCheckRequest(operation, WorkspaceId, Revision));

    private static WorkspaceCheckPlan CreatePlanInternal(
        Guid invocationId,
        EmployeeExecutionSnapshot employee,
        WorkspaceCheckRequest request)
    {
        var constructor = typeof(WorkspaceCheckPlan).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Guid), typeof(EmployeeExecutionSnapshot), typeof(WorkspaceCheckRequest)],
            modifiers: null);
        Assert.NotNull(constructor);
        return Assert.IsType<WorkspaceCheckPlan>(constructor.Invoke(
            [invocationId, employee, request]));
    }

    private sealed class CountingDockerRunner : IDockerCliRunner
    {
        internal int CallCount { get; private set; }

        public Task<DockerCliResult> RunAsync(
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(new DockerCliResult(0, "", "", false));
        }
    }
}
