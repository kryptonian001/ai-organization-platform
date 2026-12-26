using Organization.Application.Security;
using Organization.Domain.Incidents;
using System;
using System.Collections.Generic;
using System.Text;

namespace Organization.Application.Services.Incidents;

public sealed class IncidentTriageService(
    ApprovedPilotResources approvedResources)
{
    public IncidentTriageResult Triage(
        IncidentObservation observation)
    {
        ArgumentNullException.ThrowIfNull(approvedResources);

        var scope = approvedResources.Scope
            ?? throw new InvalidOperationException("No approved pilot resource scope is available");

        return IncidentTriagePolicy.Evaluate(
            observation,
            scope);
    }
}