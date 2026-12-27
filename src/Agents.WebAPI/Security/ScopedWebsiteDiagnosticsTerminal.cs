using System.Text.Json;

using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Application.Services.Incidents;

namespace Agents.WebAPI.Security;

internal sealed class ScopedWebsiteDiagnosticsTerminal(
    IEmployeeExecutionContext employeeContext,
    ResourceAuthorization authorization,
    ApprovedPilotResources approvedResources,
    IWebsiteDiagnosticEvidenceReader reader,
    TimeProvider timeProvider, 
    IncidentPilotCoordinator? incidentPilot = null)
    : IResourceReadTerminal
{
    public async Task<string> ReadAsync(
        ResourceReadRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var originalSnapshot = employeeContext.Capture();

            var scope = RequireAuthorizedScope(
                originalSnapshot,
                request);

            cancellationToken.ThrowIfCancellationRequested();

            var observation =
                incidentPilot?.IsConfigured == true
                    ? incidentPilot.FindObservation(
                        originalSnapshot.ExecutionId!.Value)
                    : await reader.ReadLatestAsync(
                        scope.OrganizationId,
                        scope.WebsiteId,
                        cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            var currentSnapshot = employeeContext.Capture();

            if (currentSnapshot != originalSnapshot ||
                RequireAuthorizedScope(currentSnapshot, request)
                    != scope)
            {
                throw new InvalidOperationException(
                    "Diagnostic authority changed.");
            }

            if (observation is null ||
                observation.IncidentId == Guid.Empty ||
                observation.ObservationId == Guid.Empty ||
                observation.OrganizationId != scope.OrganizationId ||
                observation.WebsiteId != scope.WebsiteId ||
                observation.ObservedAtUtc == default ||
                observation.ObservedAtUtc.Offset != TimeSpan.Zero ||
                observation.ObservedAtUtc > timeProvider.GetUtcNow() ||
                !Enum.IsDefined(observation.Outcome))
            {
                throw new InvalidOperationException(
                    "Diagnostic evidence is unavailable or invalid.");
            }

            return JsonSerializer.Serialize(new
            {
                observation.IncidentId,
                observation.ObservationId,
                observation.OrganizationId,
                observation.WebsiteId,
                observation.ObservedAtUtc,
                Outcome = observation.Outcome.ToString()
            });
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(
                cancellationToken);
        }
        catch
        {
            throw new InvalidOperationException(
                "Website diagnostic evidence could not be retrieved.");
        }
    }

    private PilotResourceScope RequireAuthorizedScope(
        EmployeeExecutionSnapshot snapshot,
        ResourceReadRequest request)
    {
        var scope = approvedResources.Scope
            ?? throw new InvalidOperationException(
                "Approved resource authority is unavailable.");

        if (request is null ||
            request.Operation !=
                ResourceReadOperation.ReadWebsiteDiagnostics ||
            request.Revision is not null ||
            request.ResourceId != scope.WebsiteId ||
            snapshot.RegisteredAgentKey != "SRE" ||
            authorization.GetDenialReason(
                snapshot,
                request,
                LocalOperatorAuthenticationHandler.OperatorSubject)
                is not null)
        {
            throw new InvalidOperationException(
                "Website diagnostics authorization denied.");
        }

        return scope;
    }
}