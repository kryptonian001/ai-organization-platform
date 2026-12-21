namespace Organization.Domain.WorkItems;

public enum EscalationReason
{
    AssignmentFailed = 1,
    EmployeeRequested,
    EmployeeRequestDenied,
    HumanReviewRequired
}