using Organization.Application.Security;

namespace Organization.Application.Interfaces.Monitoring;

public interface IWebsiteHealthProbe
{
    Task<int> ReadStatusAsync(
        ApprovedWebsiteMonitoring approval,
        CancellationToken cancellationToken);
}