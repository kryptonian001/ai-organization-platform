using Organization.Application.Security;
using Organization.Application.Services.Monitoring;

namespace Agents.WebAPI.Monitoring;

public sealed class WebsiteMonitoringWorker(
    WebsiteMonitoringService monitoringService,
    ApprovedWebsiteMonitoring approval,
    TimeProvider timeProvider,
    ILogger<WebsiteMonitoringWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var observation =
                    await monitoringService.CheckOnceAsync(
                        stoppingToken);

                logger.LogInformation(
                    """
                    Website observation {ObservationId}: \
                    Organization={OrganizationId}, \
                    Website={WebsiteId}, \
                    Outcome={Outcome}, \
                    Reason={Reason}, \
                    Status={StatusCode}, \
                    ElapsedMs={ElapsedMs}
                    """,
                    observation.ObservationId,
                    observation.OrganizationId,
                    observation.WebsiteId,
                    observation.Outcome,
                    observation.Reason,
                    observation.HttpStatusCode,
                    observation.Elapsed.TotalMilliseconds);

                await Task.Delay(
                    approval.Interval,
                    timeProvider,
                    stoppingToken);
            }
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
            // Expected application shutdown.
        }
    }
}