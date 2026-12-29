namespace Organization.Domain.Incidents;

public sealed record CorrelatedWebsiteIncident(
    Guid IncidentId,
    WebsiteHealthObservation FirstObservation,
    WebsiteHealthObservation LatestObservation,
    Guid? AdmittedExecutionId,
    DateTimeOffset? RecoveredAtUtc)
{
    public bool IsRecovered =>
        RecoveredAtUtc.HasValue;
}