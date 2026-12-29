using System.Text.Json;
using System.Text.Json.Serialization;

using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Monitoring;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Infrastructure.Monitoring;

const int observationCount = 2;

if (args.Length != 3 ||
    args[0] != "--ownership-reviewed" ||
    !Guid.TryParseExact(args[2], "N", out var runId))
{
    Console.Error.WriteLine(
        "Required arguments: " +
        "--ownership-reviewed <repository-sha> <run-id>");

    return 1;
}

var revision = args[1];

var scope = new PilotResourceScope(
    organizationId: "infra-010-verification",
    websiteId: "8020nutrition-fit",
    repositoryId: "ai-organization-platform",
    repositoryRevision: revision,
    engineerWorkspaceId: "verification-engineering",
    qaWorkspaceId: "verification-qa");

var resources = new ApprovedPilotResources(scope);

var approval = new ApprovedWebsiteMonitoring(
    scope,
    new Uri("https://8020nutrition.fit/"),
    TimeSpan.FromSeconds(60),
    TimeSpan.FromSeconds(10),
    TimeSpan.FromSeconds(2));

var clock = TimeProvider.System;

using var probe = new HttpWebsiteHealthProbe(approval);

var correlation = new IncidentCorrelationService(
    resources,
    approval,
    clock);

var monitoring = new WebsiteMonitoringService(
    resources,
    approval,
    probe,
    clock,
    correlation);

var jsonOptions = new JsonSerializerOptions
{
    WriteIndented = true
};

jsonOptions.Converters.Add(
    new JsonStringEnumConverter());

using var cancellation =
    new CancellationTokenSource(
        TimeSpan.FromSeconds(100));

Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

Console.WriteLine(
    JsonSerializer.Serialize(new
    {
        RunId = runId,
        Verification = "INFRA-010",
        PlatformRevision = revision,
        Endpoint = approval.Endpoint,
        approval.Interval,
        approval.Timeout,
        approval.DegradedThreshold,
        ObservationCount = observationCount,
        StartedAtUtc = clock.GetUtcNow()
    }, jsonOptions));

var httpResponses = 0;

try
{
    for (var index = 1;
         index <= observationCount;
         index++)
    {
        cancellation.Token.ThrowIfCancellationRequested();

        Console.WriteLine(
            $"CHECK {index} OF {observationCount}");

        var observation =
            await monitoring.CheckOnceAsync(
                cancellation.Token);

        var retained =
            correlation.GetRecentObservations()
                .Contains(observation);

        var activeIncident =
            correlation.ActiveIncident;

        var incidentEvidence =
            await correlation.ReadLatestAsync(
                scope.OrganizationId,
                scope.WebsiteId,
                cancellation.Token);

        var adverse =
            observation.Outcome is
                WebsiteObservationOutcome.Degraded or
                WebsiteObservationOutcome.Unavailable;

        var correlationVerified =
            retained &&
            monitoring.Latest == observation;

        if (adverse)
        {
            correlationVerified &=
                activeIncident is not null &&
                incidentEvidence is not null &&
                activeIncident.IncidentId ==
                    incidentEvidence.IncidentId &&
                incidentEvidence.ObservationId ==
                    observation.ObservationId;
        }
        else
        {
            correlationVerified &=
                incidentEvidence is null;

            if (observation.Outcome ==
                WebsiteObservationOutcome.Healthy)
            {
                correlationVerified &=
                    activeIncident is null;
            }
        }

        correlationVerified &=
            activeIncident?.AdmittedExecutionId is null;

        if (observation.HttpStatusCode.HasValue)
        {
            httpResponses++;
        }

        Console.WriteLine(
            JsonSerializer.Serialize(new
            {
                RunId = runId,
                CheckNumber = index,
                Observation = observation,
                ObservationRetained = retained,
                CorrelationVerified = correlationVerified,
                ActiveIncident = activeIncident,
                IncidentEvidence = incidentEvidence,
                RecoveredIncidents =
                    correlation.GetRecoveredIncidents()
            }, jsonOptions));

        if (!correlationVerified)
        {
            Console.Error.WriteLine(
                "FAIL: Monitoring correlation mismatch.");

            return 1;
        }

        if (index < observationCount)
        {
            Console.WriteLine(
                "Waiting for next monitoring interval.");

            await Task.Delay(
                approval.Interval,
                cancellation.Token);
        }
    }

    Console.WriteLine(
        JsonSerializer.Serialize(new
        {
            RunId = runId,
            ObservationsCompleted = observationCount,
            HttpResponsesReceived = httpResponses,
            CorrelationVerified = true,
            CompletedAtUtc = clock.GetUtcNow()
        }, jsonOptions));

    if (httpResponses != observationCount)
    {
        Console.WriteLine(
            "PARTIAL: Not every check received an HTTP response.");

        return 2;
    }

    Console.WriteLine(
        "PASS: PHYSICAL MONITORING AND CORRELATION VERIFIED");

    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine(
        "Verification canceled or overall deadline exceeded.");

    return 3;
}
catch (Exception exception)
{
    Console.Error.WriteLine(
        $"{exception.GetType().Name}: {exception.Message}");

    return 1;
}