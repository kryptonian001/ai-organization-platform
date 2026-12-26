using System;
using System.Collections.Generic;
using System.Text;

namespace Organization.Domain.Incidents;

public enum WebsiteObservationOutcome
{
    Healthy =1 ,
    Degraded = 2,
    Unavailable = 3,
    Inconclusive = 4
}

public sealed record IncidentObservation(
    Guid IncidentId,
    Guid ObservationId,
    string OrganizarionId,
    string WebsiteId,
    DateTimeOffset ObservedAt,
    WebsiteObservationOutcome Outcome);