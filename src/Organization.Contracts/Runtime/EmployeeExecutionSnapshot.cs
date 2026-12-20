namespace Organization.Contracts.Runtime;

public sealed record EmployeeExecutionSnapshot(
    string OrganizationId,
    string EmployeeId,
    string RegisteredAgentKey,
    ExecutionScopeSnapshot Scope)
{
    public Guid? ExecutionId =>
        Scope.Correlation.ExecutionId;

    public Guid? AssignmentId =>
        Scope.Correlation.AssignmentId;

    public string? InitiatingPrincipal =>
        Scope.Origin?.InitiatingPrincipal;

    public AdvisoryExecutionPurpose? Purpose =>
        Scope.Origin?.Purpose;

    public Guid? WorkItemId => null;

    public string? ResourceId => null;

    public bool HasResourceAuthority => false;
}