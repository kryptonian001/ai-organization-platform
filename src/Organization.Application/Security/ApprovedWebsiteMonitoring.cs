using Organization.Domain.Resources;

namespace Organization.Application.Security;

public sealed class ApprovedWebsiteMonitoring
{
    public string OrganizationId { get; }

    public string WebsiteId { get; }

    public Uri Endpoint { get; }

    public TimeSpan Interval { get; }

    public TimeSpan Timeout { get; }

    public TimeSpan DegradedThreshold { get; }

    public ApprovedWebsiteMonitoring(
        PilotResourceScope scope,
        Uri endpoint,
        TimeSpan interval,
        TimeSpan timeout,
        TimeSpan degradedThreshold)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(endpoint);

        if (!endpoint.IsAbsoluteUri ||
            endpoint.Scheme != Uri.UriSchemeHttps ||
            endpoint.Port != 443 ||
            endpoint.HostNameType != UriHostNameType.Dns ||
            endpoint.IsLoopback ||
            !endpoint.IdnHost.Contains('.') ||
            endpoint.IdnHost.EndsWith('.') ||
            !string.IsNullOrEmpty(endpoint.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Query) ||
            !string.IsNullOrEmpty(endpoint.Fragment))
        {
            throw new ArgumentException(
                "An approved public HTTPS endpoint is required.",
                nameof(endpoint));
        }

        if (interval < TimeSpan.FromSeconds(30) ||
            interval > TimeSpan.FromMinutes(15))
        {
            throw new ArgumentOutOfRangeException(
                nameof(interval));
        }

        if (timeout < TimeSpan.FromSeconds(1) ||
            timeout > TimeSpan.FromSeconds(30) ||
            timeout >= interval)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout));
        }

        if (degradedThreshold <= TimeSpan.Zero ||
            degradedThreshold >= timeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(degradedThreshold));
        }

        OrganizationId = scope.OrganizationId;
        WebsiteId = scope.WebsiteId;
        Endpoint = endpoint;
        Interval = interval;
        Timeout = timeout;
        DegradedThreshold = degradedThreshold;
    }
}