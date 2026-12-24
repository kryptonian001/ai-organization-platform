using System.Security.Claims;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Authentication;
using Organization.Application.Services.Security;
using Organization.Domain.Security;

namespace Agents.WebAPI.Extensions;

internal static class HumanApprovalEndpointExtension
{
    public static void MapHumanApprovalEndpoints(
        this RouteGroupBuilder endpoints,
        HumanApprovalAuthority authority)
    {
        var approvals =
            endpoints.MapGroup("/approvals")
                .RequireAuthorization(
                    LocalOperatorAuthenticationHandler
                        .PolicyName);

        approvals.MapPost(
            "",
            (
                HumanApprovalTarget? target,
                HttpContext context,
                CancellationToken cancellationToken
            ) => ExecuteAsync(
                context,
                subject => authority.Create(
                    target,
                    subject,
                    cancellationToken),
                cancellationToken));

        approvals.MapPost(
            "/{approvalId:guid}/approve",
            (
                Guid approvalId,
                HumanApprovalTarget? target,
                HttpContext context,
                CancellationToken cancellationToken
            ) => AdvanceAsync(
                approvalId,
                target,
                HumanApprovalStatus.Approved,
                context,
                cancellationToken));

        approvals.MapPost(
            "/{approvalId:guid}/reject",
            (
                Guid approvalId,
                HumanApprovalTarget? target,
                HttpContext context,
                CancellationToken cancellationToken
            ) => AdvanceAsync(
                approvalId,
                target,
                HumanApprovalStatus.Rejected,
                context,
                cancellationToken));

        approvals.MapPost(
            "/{approvalId:guid}/revoke",
            (
                Guid approvalId,
                HumanApprovalTarget? target,
                HttpContext context,
                CancellationToken cancellationToken
            ) => AdvanceAsync(
                approvalId,
                target,
                HumanApprovalStatus.Revoked,
                context,
                cancellationToken));

        approvals.MapPost(
            "/{approvalId:guid}/handoff",
            (
                Guid approvalId,
                HumanApprovalTarget? target,
                HttpContext context,
                CancellationToken cancellationToken
            ) => AdvanceAsync(
                approvalId,
                target,
                HumanApprovalStatus.Consumed,
                context,
                cancellationToken));

        Task<IResult> AdvanceAsync(
            Guid approvalId,
            HumanApprovalTarget? target,
            HumanApprovalStatus next,
            HttpContext context,
            CancellationToken cancellationToken)
        {
            return ExecuteAsync(
                context,
                subject => authority.Advance(
                    approvalId,
                    target,
                    next,
                    subject,
                    cancellationToken),
                cancellationToken);
        }
    }

    private static async Task<IResult> ExecuteAsync(
        HttpContext context,
        Func<string, HumanApproval> operation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var authentication =
            await context.AuthenticateAsync(
                LocalOperatorAuthenticationHandler.SchemeName);

        cancellationToken.ThrowIfCancellationRequested();

        var principal =
            authentication.Principal;

        var subject =
            principal?.FindFirstValue(
                ClaimTypes.NameIdentifier);

        if (!authentication.Succeeded ||
            principal?.Identity?.IsAuthenticated != true ||
            !StringComparer.Ordinal.Equals(
                subject,
                LocalOperatorAuthenticationHandler
                    .OperatorSubject))
        {
            return Results.Unauthorized();
        }

        try
        {
            var approval = operation(subject!);

            return Results.Ok(approval);
        }
        catch (InvalidOperationException)
        {
            return Results.Problem(
                title: "Human approval request denied.",
                statusCode:
                    StatusCodes.Status422UnprocessableEntity);
        }
    }
}