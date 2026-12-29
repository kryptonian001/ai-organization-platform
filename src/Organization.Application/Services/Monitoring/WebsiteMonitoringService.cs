using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Security;
using Organization.Domain.Incidents;
using Organization.Application.Services.Incidents;

namespace Organization.Application.Services.Monitoring;

public sealed class WebsiteMonitoringService(
    ApprovedPilotResources approvedResources,
    ApprovedWebsiteMonitoring approval,
    IWebsiteHealthProbe probe,
    TimeProvider timeProvider,
    IncidentCorrelationService? incidentCorrelation = null)
{
    private readonly SemaphoreSlim _executionGate = new(1, 1);

    private WebsiteHealthObservation? _latest;

    public WebsiteHealthObservation? Latest =>
        Volatile.Read(ref _latest);

    public async Task<WebsiteHealthObservation> CheckOnceAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        RequireApprovedScope();

        if (!await _executionGate.WaitAsync(
                0,
                cancellationToken))
        {
            throw new InvalidOperationException(
                "A website health check is already active.");
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var startedAt = timeProvider.GetTimestamp();

            using var deadline = new CancellationTokenSource(
                approval.Timeout,
                timeProvider);

            using var linked =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    deadline.Token);

            int? statusCode = null;

            WebsiteObservationReason? failure = null;

            try
            {
                statusCode = await probe.ReadStatusAsync(
                    approval,
                    linked.Token);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
                when (deadline.IsCancellationRequested)
            {
                failure = WebsiteObservationReason.RequestTimeout;
            }
            catch (HttpRequestException)
            {
                failure = WebsiteObservationReason.TransportFailure;
            }
            catch (OperationCanceledException)
            {
                failure = WebsiteObservationReason.TransportFailure;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var elapsed = timeProvider.GetElapsedTime(startedAt);

            if (deadline.IsCancellationRequested ||
                elapsed >= approval.Timeout)
            {
                statusCode = null;
                failure = WebsiteObservationReason.RequestTimeout;
            }

            var (outcome, reason) = Classify(
                statusCode,
                elapsed,
                failure);

            var observation = new WebsiteHealthObservation(
                Guid.NewGuid(),
                approval.OrganizationId,
                approval.WebsiteId,
                timeProvider.GetUtcNow().ToUniversalTime(),
                outcome,
                reason,
                statusCode,
                elapsed);

            cancellationToken.ThrowIfCancellationRequested();

            incidentCorrelation?.Record(observation,cancellationToken);

            Volatile.Write(ref _latest, observation);

            return observation;
        }
        finally
        {
            _executionGate.Release();
        }
    }

    private void RequireApprovedScope()
    {
        var scope = approvedResources.Scope;

        if (scope is null ||
            !StringComparer.Ordinal.Equals(
                scope.OrganizationId,
                approval.OrganizationId) ||
            !StringComparer.Ordinal.Equals(
                scope.WebsiteId,
                approval.WebsiteId))
        {
            throw new InvalidOperationException(
                "Website monitoring authority is unavailable.");
        }
    }

    private (
        WebsiteObservationOutcome Outcome,
        WebsiteObservationReason Reason)
        Classify(
            int? statusCode,
            TimeSpan elapsed,
            WebsiteObservationReason? failure)
    {
        if (failure == WebsiteObservationReason.RequestTimeout)
        {
            return (
                WebsiteObservationOutcome.Unavailable,
                WebsiteObservationReason.RequestTimeout);
        }

        if (failure is not null)
        {
            return (
                WebsiteObservationOutcome.Inconclusive,
                failure.Value);
        }

        if (statusCode is >= 200 and <= 299)
        {
            return elapsed > approval.DegradedThreshold
                ? (
                    WebsiteObservationOutcome.Degraded,
                    WebsiteObservationReason.SlowResponse)
                : (
                    WebsiteObservationOutcome.Healthy,
                    WebsiteObservationReason.SuccessfulResponse);
        }

        return statusCode switch
        {
            408 => (
                WebsiteObservationOutcome.Degraded,
                WebsiteObservationReason.RemoteTimeout),

            429 => (
                WebsiteObservationOutcome.Degraded,
                WebsiteObservationReason.RemoteThrottling),

            >= 500 and <= 599 => (
                WebsiteObservationOutcome.Unavailable,
                WebsiteObservationReason.ServerError),

            _ => (
                WebsiteObservationOutcome.Inconclusive,
                WebsiteObservationReason.UnexpectedStatus)
        };
    }
}