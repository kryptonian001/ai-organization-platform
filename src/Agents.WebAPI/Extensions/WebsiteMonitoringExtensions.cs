using Agents.WebAPI.Monitoring;

using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Security;
using Organization.Application.Services.Monitoring;
using Organization.Infrastructure.Monitoring;

namespace Agents.WebAPI.Extensions;

public static class WebsiteMonitoringExtensions
{
    public static IServiceCollection AddWebsiteMonitoring(
        this IServiceCollection services,
        ApprovedWebsiteMonitoring? approval)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (approval is null)
        {
            return services;
        }

        services.AddSingleton(approval);

        services.AddSingleton<IWebsiteHealthProbe>(_ =>
            new HttpWebsiteHealthProbe(approval));

        services.AddSingleton<WebsiteMonitoringService>();

        services.AddHostedService<WebsiteMonitoringWorker>();

        return services;
    }
}