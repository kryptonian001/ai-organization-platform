namespace Organization.Contracts.Runtime;

public sealed record AdvisoryExecutionOrigin(
    string InitiatingPrincipal,
    AdvisoryExecutionPurpose Purpose);