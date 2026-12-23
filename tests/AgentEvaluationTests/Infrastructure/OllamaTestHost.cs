using System.Net.Http;
using System.Reflection;
using AI.Ollama;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Employees;
using Xunit;
using AI.Ollama.Transport;

namespace AgentEvaluationTests.Infrastructure;

internal static class OllamaTestHost
{
    // Upper bound for synthetic signals; only reached when a test is already failing.
    internal static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    private static readonly string[] AgentKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    // Program.cs reads these before the host is built, so they must be host settings.
    private static readonly string[] ProviderSelectionKeys =
        ["Inference:Provider", "Inference:EnableLocalInference"];

    internal static Dictionary<string, string?> LocalSettings() =>
        new()
        {
            ["Inference:Provider"] = "Ollama",
            ["Inference:EnableLocalInference"] = "true",
            [LocalOperatorAuthenticationHandler.CredentialDigestConfigurationKey] =
                SyntheticIntegrationTestHost.OperatorCredentialDigest
        };

    internal static WebApplicationFactory<Program> Create(
        string environment,
        IReadOnlyDictionary<string, string?> settings,
        ICollection<ServiceDescriptor>? registrations = null) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                foreach (var key in ProviderSelectionKeys)
                {
                    if (settings.TryGetValue(key, out var value) && value is not null)
                    {
                        builder.UseSetting(key, value);
                    }
                }

                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddInMemoryCollection(settings);
                });
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IEmployeeDirectoryStore>();
                    services.AddSingleton<IEmployeeDirectoryStore,
                        SyntheticEmployeeDirectoryStore>();
                    if (registrations is not null)
                    {
                        foreach (var descriptor in services)
                        {
                            registrations.Add(descriptor);
                        }
                    }
                });
            });

    /// <summary>
    /// Replaces only the socket handler beneath the production request gate of each
    /// production-composed keyed client. Must run before the first request. Fails
    /// closed if the expected production object graph is not found.
    /// </summary>
    internal static void SubstituteTerminal(
        IServiceProvider services,
        HttpMessageHandler terminal)
    {
        var httpClientField = typeof(OllamaChatClient).GetField(
            "_httpClient", BindingFlags.Instance | BindingFlags.NonPublic);
        var handlerField = typeof(HttpMessageInvoker).GetField(
            "_handler", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(httpClientField);
        Assert.NotNull(handlerField);

        foreach (var key in AgentKeys)
        {
            var client = services.GetRequiredKeyedService<IChatClient>(key);
            var adapter = Assert.IsType<OllamaChatClient>(
                client.GetService(typeof(OllamaChatClient)));
            var httpClient = Assert.IsType<HttpClient>(httpClientField.GetValue(adapter));
            var gate = Assert.IsType<OllamaRequestGateHandler>(
                handlerField.GetValue(httpClient));
            var productionTerminal = Assert.IsType<SocketsHttpHandler>(gate.InnerHandler);

            gate.InnerHandler = terminal;
            productionTerminal.Dispose();
        }
    }

    internal static async Task UntilDispatchedAsync(Task dispatched, Task operation)
    {
        await Task.WhenAny(dispatched, operation)
            .WaitAsync(WaitLimit, TestContext.Current.CancellationToken);

        if (!dispatched.IsCompleted)
        {
            await operation;
            Assert.Fail("The operation completed without reaching the synthetic terminal.");
        }
    }
}
