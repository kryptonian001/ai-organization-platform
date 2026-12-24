using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Security;

using AI.Ollama;
using Microsoft.Extensions.AI;

using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Domain.Employees;

namespace Agents.WebAPI.Extensions;

internal delegate OllamaChatClient
    OllamaClientConstructionOverride(
        Func<Guid> authorize,
        OllamaExecutionQuota quota);

public static class OllamaProviderExtensions
{
    public static IServiceCollection AddOllamaProvider(
        this IServiceCollection services,
        IEnumerable<string> agentNames)
    {
        services.AddSingleton<OllamaExecutionQuota>();

        foreach (var agentName in agentNames)
        {
            services.AddKeyedSingleton<IEmployeeExecutionContext>(
                agentName,
                (sp, key) =>
                    new DirectoryEmployeeExecutionContext(
                        sp.GetRequiredService<EmployeeDirectory>(),
                        sp.GetRequiredService<IUsageExecutionContext>(),
                        (string)key!));

            services.AddKeyedSingleton<IChatClient>(
                agentName,
                (sp, key) =>
                {
                    var agentKey = (string)key!;

                    var directory =
                        sp.GetRequiredService<EmployeeDirectory>();

                    var employee =
                        directory.RequireActive(agentKey);

                    var employeeContext =
                        sp.GetRequiredKeyedService<
                            IEmployeeExecutionContext>(key);

                    var admission =
                        new OllamaExecutionAdmission(
                            employeeContext,
                            sp.GetRequiredService<
                                IExecutionLifecycleStore>());

                    var quota =
                        sp.GetRequiredService<OllamaExecutionQuota>();

                    var constructionOverride =
                        sp.GetService<OllamaClientConstructionOverride>();

                    var provider = constructionOverride is null
                        ? new OllamaChatClient(
                            admission.Authorize,
                            quota)
                        : constructionOverride(
                            admission.Authorize,
                            quota)
                            ?? throw new InvalidOperationException(
                                "Ollama client construction returned null.");

                    return new UsageTrackingChatClient(
                        provider,
                        sp.GetRequiredService<IUsageRecorder>(),
                        sp.GetRequiredService<IUsageExecutionContext>(),
                        agentKey,
                        OllamaPolicy.Provider,
                        OllamaPolicy.Model,
                        sp.GetRequiredService<
                            ILogger<UsageTrackingChatClient>>(),
                        timeProvider:
                            sp.GetRequiredService<TimeProvider>(),
                        organizationIdentity:
                            directory.OrganizationId,
                        employeeIdentity:
                            employee.Id,
                        employeeExecutionContext:
                            employeeContext);
                });
        }

        return services;
    }
}