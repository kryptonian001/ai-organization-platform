namespace Organization.Application.Runtime;

public enum UsageCorrelationStatus
{
    Unassigned = 1,
    MatchedAssignment = 2,
    UnknownAssignment = 3,
    EmployeeMismatch = 4,
    OrganizationMismatch = 5,
    MissingOrganization = 6
}