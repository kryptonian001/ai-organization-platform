using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;

namespace Agents.WebAPI.Security;

internal sealed class ScopedRepositoryReadTerminal(
    IEmployeeExecutionContext employeeContext,
    ResourceAuthorization authorization,
    ApprovedPilotResources approvedResources,
    RepositoryReadCredentialBinding? credentialBinding,
    IRepositoryReadCredentialSource credentialSource,
    IRepositoryRevisionProbe probe)
    : IResourceReadTerminal
{
    public async Task<string> ReadAsync(
        ResourceReadRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        EmployeeExecutionSnapshot originalSnapshot;

        try
        {
            originalSnapshot = employeeContext.Capture();

            EnsureAuthorized(originalSnapshot, request);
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
                "Repository credential authorization denied.");
        }

        string? credential;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            credential = credentialSource.ReadCredential();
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
                "Repository credential unavailable.");
        }

        if (!IsValidCredential(credential))
        {
            throw new InvalidOperationException(
                "Repository credential unavailable.");
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            EnsureAuthorizationUnchanged(
                originalSnapshot,
                request);

            var outcome = await probe.ProbeAsync(
                request,
                credential!,
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            EnsureAuthorizationUnchanged(
                originalSnapshot,
                request);

            return outcome switch
            {
                RepositoryRevisionProbeOutcome.Found =>
                    "RepositoryRevisionFound",

                RepositoryRevisionProbeOutcome.NotFound =>
                    "RepositoryRevisionNotFound",

                _ => throw new InvalidOperationException(
                    "Unsupported repository probe outcome.")
            };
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
                "Repository read failed.");
        }
    }

    private void EnsureAuthorized(
        EmployeeExecutionSnapshot snapshot,
        ResourceReadRequest request)
    {
        if (request is null ||
            request.Operation !=
                ResourceReadOperation.ReadRepositoryRevision)
        {
            throw new InvalidOperationException(
                "Repository read operation required.");
        }

        var approvedScope = approvedResources.Scope;

        if (credentialBinding is null ||
            approvedScope is null ||
            credentialBinding.Scope != approvedScope)
        {
            throw new InvalidOperationException(
                "Repository credential binding unavailable.");
        }

        var scope = credentialBinding.Scope;

        if (!StringComparer.Ordinal.Equals(
                snapshot.OrganizationId,
                scope.OrganizationId) ||
            !StringComparer.Ordinal.Equals(
                request.ResourceId,
                scope.RepositoryId) ||
            !StringComparer.Ordinal.Equals(
                request.Revision,
                scope.RepositoryRevision))
        {
            throw new InvalidOperationException(
                "Repository credential scope mismatch.");
        }

        if (authorization.GetDenialReason(
                snapshot,
                request,
                LocalOperatorAuthenticationHandler
                    .OperatorSubject) is not null)
        {
            throw new InvalidOperationException(
                "Repository resource authorization denied.");
        }
    }

    private void EnsureAuthorizationUnchanged(
        EmployeeExecutionSnapshot originalSnapshot,
        ResourceReadRequest request)
    {
        var currentSnapshot = employeeContext.Capture();

        if (currentSnapshot != originalSnapshot)
        {
            throw new InvalidOperationException(
                "Repository authorization context changed.");
        }

        EnsureAuthorized(currentSnapshot, request);
    }

    private static bool IsValidCredential(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value.Length is < 16 or > 512)
        {
            return false;
        }

        return value.All(c =>
            c is >= 'a' and <= 'z' or
                 >= 'A' and <= 'Z' or
                 >= '0' and <= '9' or
                 '_' or '-' or '.');
    }
}