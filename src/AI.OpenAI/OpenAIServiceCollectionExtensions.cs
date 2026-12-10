using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;
using OpenAI.Chat;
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
        services.TryAddSingleton<OpenAIClientOptions>();

        foreach (var clientKey in clientKeys)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(clientKey);

            services.AddKeyedSingleton<OpenAIProcessingTierChatClient>(
                clientKey,
                (serviceProvider, _) =>
                {
                    var settings = serviceProvider
                        .GetRequiredService<OpenAIProviderSettings>();
                    var providerClient = new ChatClient(
                            settings.Model,
                            new ApiKeyCredential(settings.ApiKey),
                            serviceProvider.GetRequiredService<OpenAIClientOptions>())
                        .AsIChatClient();

                    return new OpenAIProcessingTierChatClient(
                        providerClient,
                        settings.Model);
                });
        }

        return services;
    }
}
