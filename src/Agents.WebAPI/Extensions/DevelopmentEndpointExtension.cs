using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Models;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using System.Security.Claims;
using Organization.Application.Exceptions;
using Organization.Application.Services.Runtime;
using Organization.Domain.Executions;
using Organization.Application.Runtime;
using Organization.Domain.Employees;

using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Application.Services.Incidents;

namespace Agents.WebAPI.Extensions;

public static class DevelopmentEndpointExtension
{
    public static void MapDevelopmentEndpoints(this WebApplication app, bool useOllama = false)
    {
        var endpoints = app
            .MapGroup("/test")
            .RequireAuthorization(
                LocalOperatorAuthenticationHandler.PolicyName);

        var incidentPilot = app.Services.GetRequiredService<IncidentPilotCoordinator>();
        
        var approvalAuthority = new HumanApprovalAuthority(app.Services.GetRequiredService<EmployeeDirectory>(),
        app.Services.GetRequiredService<IExecutionLifecycleStore>(),
        app.Services.GetRequiredService<ApprovedPilotResources>(),
        app.Services.GetRequiredService<IToolAuditJournal>(),
        app.Services.GetRequiredService<TimeProvider>(),
        LocalOperatorAuthenticationHandler.OperatorSubject, incidentPilot);

        endpoints.MapHumanApprovalEndpoints(approvalAuthority);

        if (incidentPilot.IsConfigured)
        {
            endpoints.MapGet(
                "/incidents/{executionId:guid}/assessment",
                (Guid executionId) =>
                {
                    var assessment =
                        incidentPilot.Assess(executionId);

                    return assessment is null
                        ? Results.NotFound()
                        : Results.Ok(assessment);
                });
        }


        if (!useOllama)
        {
            endpoints.MapGet(
                "/usage/{executionId:guid}/cost",
                (
                    Guid executionId,
                    IUsageRecorder recorder,
                    IFinancialUsageRecorder financialRecorder,
                    IUsageCostAggregator aggregator) =>
                {
                    if (executionId == Guid.Empty)
                    {
                        return Results.BadRequest(
                            "Execution ID is required.");
                    }

                    var records = recorder.GetRecords();

                    if (!records.Any(record => record.ExecutionId == executionId))
                    {
                        return Results.NotFound();
                    }

                    var financialSnapshot = financialRecorder.GetFinancialSnapshot();
                    var summary = aggregator.Aggregate(
                        new UsageCostAggregationQuery(executionId: executionId),
                        records,
                        financialSnapshot.Records,
                        financialSnapshot.ConflictingRequestIds);

                    return Results.Ok(summary);
                });
        }
        else
        {
            endpoints.MapGet(
                "/usage/{executionId:guid}/cost",
                (Guid executionId, IUsageRecorder recorder) =>
                {
                    if (executionId == Guid.Empty)
                    {
                        return Results.BadRequest(
                            "Execution ID is required.");
                    }

                    if (recorder.GetRecords(executionId).Count() == 0)
                    {
                        return Results.NotFound();
                    }

                    return Results.Problem(
                        title: "Local inference cost unavailable.",
                        detail: "Token usage may be available, but local " +
                                "operational costs are not calculated.",
                        statusCode: StatusCodes.Status422UnprocessableEntity);
                });
        }

        endpoints.MapGet(
        "/usage",
        (IUsageRecorder recorder) =>
        {
            return Results.Ok(recorder.GetRecords());
        });

        endpoints.MapGet(
            "/usage/{executionId:guid}",
            (
                Guid executionId,
                IUsageRecorder recorder
            ) =>
            {
                return Results.Ok(
                    recorder.GetRecords(executionId));
            });

        endpoints.MapPost("/cto/delegate", async (
        DelegationRequest request,
        IDelegationService delegationService,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
        {
            try
            {
                var origin = CreateAdvisoryOrigin(
                                httpContext,
                                AdvisoryExecutionPurpose.Delegation);

                var result = await delegationService.ExecuteAsync(
                    request,
                    origin,
                    cancellationToken);

                return Results.Ok(result);
            }
            catch (ArgumentException)
            {
                return Results.BadRequest(new
                {
                    Error = "Invalid delegation request."
                });
            }
            catch (ExecutionBusyException)
            {
                return Results.Conflict(new
                {
                    Error = "Another organizational execution is active."
                });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(
                    title: "Delegation execution rejected or failed.",
                    detail: ex.Message,
                    statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        });

        endpoints.MapPost("/workflows/incident", async (
            [FromKeyedServices("incident-investigation-agent")]
            AIAgent workflowAgent,

            IncidentTestRequest request,

            IUsageExecutionContext usageExecutionContext,

            ExecutionLifecycleRunner lifecycleRunner,

            HttpContext httpContext,

            CancellationToken cancellationToken,
            EmployeeDirectory employeeDirectory) =>
        {
            var executionId = Guid.NewGuid();

            var origin = CreateAdvisoryOrigin(
                httpContext,
                AdvisoryExecutionPurpose.IncidentInvestigation);

            try
            {
                return await lifecycleRunner.RunAsync<IResult>(
                    executionId,
                    AdvisoryExecutionPurpose.IncidentInvestigation,
                    origin,

                    async () =>
                    {
                        using var executionScope =
                            usageExecutionContext.BeginAdvisoryScope(
                                executionId,
                                origin);

                        var startedAt = DateTimeOffset.UtcNow;

                        var incidentPrompt =
                            AdvisoryPromptBoundary.CreateIncidentPrompt(
                                request.IncidentDetails);

                        var response = await workflowAgent.RunAsync(
                            incidentPrompt,
                            cancellationToken: cancellationToken);

                        var completedAt = DateTimeOffset.UtcNow;

                        return Results.Ok(new
                        {
                            Workflow = "incident-investigation",
                            ExecutionId = executionId,
                            StartedAt = startedAt,
                            CompletedAt = completedAt,
                            DurationMilliseconds =
                                (completedAt - startedAt).TotalMilliseconds,
                            Response = response.Text
                        });
                    },

                    _ => ExecutionLifecycleStatus.Completed,

                    cancellationToken, new WorkItemSeed(employeeDirectory.OrganizationId, request.IncidentDetails ?? string.Empty));
            }
            catch (ExecutionBusyException)
            {
                return Results.Conflict(new
                {
                    Error = "Another organizational execution is active."
                });
            }
        });

        //app.MapGet("/test/cto/assessment", async (
        //[FromKeyedServices("CTO")] AIAgent agent,
        //CancellationToken cancellationToken) =>
        //{
        //    var response = await agent.RunAsync<CtoAssessment>(
        //        """
        //    Retrieve the current organizational information
        //    using your available tools.

        //    Assess the organization and identify its risks.

        //    Recommend three development priorities in
        //    order of importance.

        //    Identify whether any recommendations require
        //    human approval.
        //    """,
        //        cancellationToken: cancellationToken);

        //    return Results.Ok(response.Result);
        //});

        //app.MapGet("/test/cto/session", async (
        //[FromKeyedServices("CTO")] AIAgent agent,
        //CancellationToken cancellationToken) =>
        //{
        //    var session = await agent.CreateSessionAsync(
        //        cancellationToken);

        //    var firstResponse = await agent.RunAsync(
        //        """
        //    Our current project is called Project Phoenix.
        //    Its primary objective is website reliability.
        //    Remember this information.
        //    """,
        //        session,
        //        cancellationToken: cancellationToken);

        //    var secondResponse = await agent.RunAsync(
        //        """
        //    What is our current project name
        //    and its primary objective?
        //    """,
        //        session,
        //        cancellationToken: cancellationToken);

        //    var independentSession = await agent.CreateSessionAsync(
        //    cancellationToken);

        //    var independentResponse = await agent.RunAsync(
        //        """
        //What project name and primary objective
        //did I previously provide in this conversation?

        //If no information was provided, say UNKNOWN.
        //Do not guess or invoke tools.
        //""",
        //        independentSession,
        //        cancellationToken: cancellationToken);


        //    return Results.Ok(new
        //    {
        //        FirstResponse = firstResponse.Text,
        //        SecondResponse = secondResponse.Text,
        //        IndependentResponse = independentResponse.Text
        //    });
        //});

        //app.MapPost("/test/cto/session/save", async (
        //    [FromKeyedServices("CTO")] AIAgent agent,
        //    CancellationToken cancellationToken) =>
        //{
        //    var session = await agent.CreateSessionAsync(
        //        cancellationToken);

        //    var referenceCode = Guid.NewGuid().ToString("N");

        //    var response = await agent.RunAsync(
        //        $"""
        //        Our current project is Project Phoenix.
        //        Its primary objective is website reliability.
        //        Its reference code is {referenceCode}.

        //        Acknowledge this information.
        //        """,
        //        session,
        //        cancellationToken: cancellationToken);

        //    var serializedSession =
        //        await agent.SerializeSessionAsync(
        //            session,
        //            cancellationToken: cancellationToken);

        //    var directory = Path.Combine(
        //        Environment.GetFolderPath(
        //            Environment.SpecialFolder.LocalApplicationData),
        //        "AgentOrganization",
        //        "Sessions");

        //    Directory.CreateDirectory(directory);

        //    var filePath = Path.Combine(
        //        directory, "cto-session.json");

        //    await File.WriteAllTextAsync(
        //        filePath,
        //        serializedSession.GetRawText(),
        //        cancellationToken);

        //    return Results.Ok(new
        //    {
        //        Message = "Session saved successfully.",
        //        ReferenceCode = referenceCode,
        //        FilePath = filePath,
        //        Response = response.Text
        //    });
        //});


        //app.MapPost("/test/cto/session/restore", async (
        //    [FromKeyedServices("CTO")] AIAgent agent,
        //    CancellationToken cancellationToken) =>
        //{
        //    var filePath = Path.Combine(
        //        Environment.GetFolderPath(
        //            Environment.SpecialFolder.LocalApplicationData),
        //        "AgentOrganization",
        //        "Sessions",
        //        "cto-session.json");

        //    if (!File.Exists(filePath))
        //    {
        //        return Results.NotFound(
        //            "No saved CTO session was found.");
        //    }

        //    var json = await File.ReadAllTextAsync(
        //        filePath,
        //        cancellationToken);

        //    using var document = JsonDocument.Parse(json);

        //    var session = await agent.DeserializeSessionAsync(
        //        document.RootElement,
        //        cancellationToken: cancellationToken);

        //    var response = await agent.RunAsync(
        //        """
        //        What project name, primary objective,
        //        and reference code were previously provided
        //        in this conversation?

        //        Do not guess or invoke tools.
        //        """,
        //        session,
        //        cancellationToken: cancellationToken);

        //    return Results.Ok(new
        //    {
        //        Message = "Session restored successfully.",
        //        Response = response.Text
        //    });
        //});
    }

    private static AdvisoryExecutionOrigin CreateAdvisoryOrigin(
    HttpContext httpContext,
    AdvisoryExecutionPurpose purpose)
    {
        var principal = httpContext.User;

        var subject = principal.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (principal.Identity?.IsAuthenticated != true ||
            !StringComparer.Ordinal.Equals(
                subject,
                LocalOperatorAuthenticationHandler.OperatorSubject))
        {
            throw new InvalidOperationException(
                "Trusted initiating operator is required.");
        }

        return new AdvisoryExecutionOrigin(
            subject!,
            purpose);
    }
}
