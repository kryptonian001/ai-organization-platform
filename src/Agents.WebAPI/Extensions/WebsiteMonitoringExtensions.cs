using Agents.WebAPI.Monitoring;

using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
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

        services.AddSingleton<IncidentCorrelationService>();

        services.AddSingleton<ICorrelatedIncidentEvidenceReader>(
            sp => sp.GetRequiredService<
                IncidentCorrelationService>());

        services.AddSingleton<IWebsiteDiagnosticEvidenceReader>(
            sp => sp.GetRequiredService<
                ICorrelatedIncidentEvidenceReader>());

        services.AddSingleton<WebsiteMonitoringService>(
            sp => new WebsiteMonitoringService(
                sp.GetRequiredService<ApprovedPilotResources>(),
                approval,
                sp.GetRequiredService<IWebsiteHealthProbe>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IncidentCorrelationService>()));

        services.AddHostedService<WebsiteMonitoringWorker>();

        return services;
    }
}