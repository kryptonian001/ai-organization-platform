using Organization.Domain.Incidents;

namespace Organization.Application.Interfaces.Security;

public interface IWebsiteDiagnosticEvidenceReader
{
    Task<IncidentObservation?> ReadLatestAsync(
        string organizationId,
        string websiteId,
        CancellationToken cancellationToken);
}