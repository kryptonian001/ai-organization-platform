namespace Organization.Contracts.Financial;

public sealed class UsageCostAggregationQuery
{
    public UsageCostAggregationQuery(
        DateTimeOffset? startInclusive = null,
        DateTimeOffset? endExclusive = null,
        string? organizationIdentity = null,
        string? employeeIdentity = null,
        Guid? executionId = null,
        Guid? assignmentId = null,
        string? provider = null,
        string? reportedModel = null,
        string? processingTier = null)
    {
        if (startInclusive.HasValue != endExclusive.HasValue ||
            (startInclusive.HasValue && startInclusive.Value == default) ||
            (endExclusive.HasValue && endExclusive.Value == default) ||
            (startInclusive.HasValue && endExclusive.HasValue &&
             endExclusive.Value < startInclusive.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(endExclusive),
                "A time range must provide a valid inclusive start and exclusive end.");
        }

        if (executionId == Guid.Empty || assignmentId == Guid.Empty)
        {
            throw new ArgumentException("Specified correlation identifiers cannot be empty.");
        }

        StartInclusive = startInclusive;
        EndExclusive = endExclusive;
        OrganizationIdentity = Normalize(organizationIdentity, nameof(organizationIdentity));
        EmployeeIdentity = Normalize(employeeIdentity, nameof(employeeIdentity));
        ExecutionId = executionId;
        AssignmentId = assignmentId;
        Provider = Normalize(provider, nameof(provider));
        ReportedModel = Normalize(reportedModel, nameof(reportedModel));
        ProcessingTier = Normalize(processingTier, nameof(processingTier));
    }

    public DateTimeOffset? StartInclusive { get; }
    public DateTimeOffset? EndExclusive { get; }
    public string? OrganizationIdentity { get; }
    public string? EmployeeIdentity { get; }
    public Guid? ExecutionId { get; }
    public Guid? AssignmentId { get; }
    public string? Provider { get; }
    public string? ReportedModel { get; }
    public string? ProcessingTier { get; }

    private static string? Normalize(string? value, string parameterName)
    {
        if (value is not null && string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A supplied filter cannot be empty.", parameterName);
        }

        return value;
    }
}
