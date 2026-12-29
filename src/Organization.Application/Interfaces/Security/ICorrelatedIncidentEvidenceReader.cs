using Organization.Domain.Incidents;

namespace Organization.Application.Interfaces.Security;

public interface ICorrelatedIncidentEvidenceReader
    : IWebsiteDiagnosticEvidenceReader
{
    bool TryClaimIncident(
        IncidentObservation expectedObservation,
        Guid executionId,
        CancellationToken cancellationToken);
}