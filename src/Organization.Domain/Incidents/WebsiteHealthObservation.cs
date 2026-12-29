namespace Organization.Domain.Incidents;

public enum WebsiteObservationReason
{
    SuccessfulResponse = 1,
    SlowResponse = 2,
    ServerError = 3,
    RequestTimeout = 4,
    TransportFailure = 5,
    UnexpectedStatus = 6,
    RemoteThrottling = 7,
    RemoteTimeout = 8
}

public sealed record WebsiteHealthObservation(
    Guid ObservationId,
    string OrganizationId,
    string WebsiteId,
    DateTimeOffset ObservedAtUtc,
    WebsiteObservationOutcome Outcome,
    WebsiteObservationReason Reason,
    int? HttpStatusCode,
    TimeSpan Elapsed);