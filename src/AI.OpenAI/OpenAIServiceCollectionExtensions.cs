using Organization.Application.Services.Financial;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;
using OpenAI.Chat;
using System.ClientModel.Primitives;
using System.ClientModel;
using AI.OpenAI.Middleware;


namespace AI.OpenAI;

public sealed class OpenAIProviderSettings
{
    public OpenAIProviderSettings(string model, string apiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        Model = model;
        ApiKey = apiKey;
    }

    public string Model { get; }

    public string ApiKey { get; }
}

public static class OpenAIServiceCollectionExtensions
{
    public static IServiceCollection AddOpenAIProviderClients(
        this IServiceCollection services,
        IEnumerable<string> clientKeys,
        Func<IServiceProvider, OpenAIProviderSettings> settingsFactory)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(clientKeys);
        ArgumentNullException.ThrowIfNull(settingsFactory);

        services.AddSingleton(settingsFactory);
        services.TryAddSingleton<OpenAIClientOptions>(_ => new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(0)
        });

        foreach (var clientKey in clientKeys)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(clientKey);

            services.AddKeyedSingleton<OpenAIProcessingTierChatClient>(
                clientKey,
                (serviceProvider, _) =>
                {
                    var settings = serviceProvider
                        .GetRequiredService<OpenAIProviderSettings>();

                    var credentials = new ApiKeyCredential(settings.ApiKey);
                    var configuredOptions = serviceProvider
                        .GetRequiredService<OpenAIClientOptions>();
                    var clientOptions = new OpenAIClientOptions
                    {
                        Endpoint = configuredOptions.Endpoint,
                        OrganizationId = configuredOptions.OrganizationId,
                        ProjectId = configuredOptions.ProjectId,
                        UserAgentApplicationId = configuredOptions.UserAgentApplicationId,
                        RetryPolicy = new ClientRetryPolicy(0),
                        MessageLoggingPolicy = configuredOptions.MessageLoggingPolicy,
                        Transport = configuredOptions.Transport,
                        NetworkTimeout = configuredOptions.NetworkTimeout,
                        ClientLoggingOptions = configuredOptions.ClientLoggingOptions,
                        EnableDistributedTracing = configuredOptions.EnableDistributedTracing
                    };

                    var providerClient = new ChatClient(
                            settings.Model,
                            credentials,
                            clientOptions)
                        .AsIChatClient();

                    var outputTokenLimitPolicy =
                        serviceProvider.GetRequiredService<OutputTokenLimitPolicy>();

                    return new OpenAIProcessingTierChatClient(
                        providerClient,
                        settings.Model,
                        outputTokenLimitPolicy);
                });
        }

        return services;
    }
}
