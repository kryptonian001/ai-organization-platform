using Organization.Application.Services.Financial;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;
using OpenAI.Chat;
using System.ClientModel.Primitives;
using System.ClientModel;
using AI.OpenAI.Middleware;

using AI.OpenAI.Transport;
using Organization.Application.Exceptions;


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

        services.TryAddSingleton<OpenAIRequestValidator>();

        services.TryAddSingleton<HttpMessageHandler>(_ =>
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            });

        services.TryAddSingleton<OpenAITransportFactory>();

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

                    if (configuredOptions.Transport is not null)
                    {
                        throw new ProviderRequestRejectedException(
                            "Replacing the mandatory provider transport is forbidden.");
                    }

                    if (configuredOptions.Endpoint is not null &&
                        configuredOptions.Endpoint !=
                            new Uri("https://api.openai.com/v1"))
                    {
                        throw new ProviderRequestRejectedException(
                            "Replacing the approved provider endpoint is forbidden.");
                    }

                    var transportFactory = serviceProvider
                        .GetRequiredService<OpenAITransportFactory>();

                    var clientOptions = new OpenAIClientOptions
                    {
                        Endpoint = new Uri("https://api.openai.com/v1"),
                        OrganizationId = configuredOptions.OrganizationId,
                        ProjectId = configuredOptions.ProjectId,
                        UserAgentApplicationId = configuredOptions.UserAgentApplicationId,
                        RetryPolicy = new ClientRetryPolicy(0),
                        MessageLoggingPolicy = configuredOptions.MessageLoggingPolicy,
                        Transport = transportFactory.CreateTransport(),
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

        services.TryAddSingleton<OpenAITransportFactory>();


        return services;
    }
}
