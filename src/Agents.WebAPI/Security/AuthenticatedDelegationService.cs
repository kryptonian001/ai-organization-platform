using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Services.Delegation;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;

namespace Agents.WebAPI.Security;

internal sealed class AuthenticatedDelegationService(
    DelegationService inner,
    IHttpContextAccessor httpContextAccessor)
    : IDelegationService
{
    public Task<DelegationResult> ExecuteAsync(
        DelegationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        throw new InvalidOperationException(
            "Trusted initiating operator is required.");
    }

    public async Task<DelegationResult> ExecuteAsync(
        DelegationRequest request,
        AdvisoryExecutionOrigin origin,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(origin);

        if (origin.Purpose !=
            AdvisoryExecutionPurpose.Delegation)
        {
            throw new ArgumentException(
                "Invalid delegation execution purpose.",
                nameof(origin));
        }

        var context = httpContextAccessor.HttpContext;

        if (context is null ||
            !StringComparer.Ordinal.Equals(
                origin.InitiatingPrincipal,
                LocalOperatorAuthenticationHandler.OperatorSubject))
        {
            throw new InvalidOperationException(
                "Trusted initiating operator is required.");
        }

        var authentication = await context.AuthenticateAsync(
            LocalOperatorAuthenticationHandler.SchemeName);

        cancellationToken.ThrowIfCancellationRequested();

        var principal = authentication.Principal;

        var authenticatedSubject =
            principal?.FindFirstValue(
                ClaimTypes.NameIdentifier);

        if (!authentication.Succeeded ||
            principal?.Identity?.IsAuthenticated != true ||
            !StringComparer.Ordinal.Equals(
                authenticatedSubject,
                LocalOperatorAuthenticationHandler.OperatorSubject) ||
            !StringComparer.Ordinal.Equals(
                authenticatedSubject,
                origin.InitiatingPrincipal))
        {
            throw new InvalidOperationException(
                "Trusted initiating operator is required.");
        }

        return await inner.ExecuteAsync(
            request,
            origin,
            cancellationToken);
    }
}