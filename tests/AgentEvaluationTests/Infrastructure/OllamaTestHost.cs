using AI.Ollama;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Extensions;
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
        SyntheticOllamaTerminalHandler terminal,
        ICollection<ServiceDescriptor>? registrations = null)
    {
        ArgumentNullException.ThrowIfNull(terminal);
        return CreateCore(environment, settings, terminal, registrations);
    }

    internal static WebApplicationFactory<Program> CreateForRegistrationInspection(
        string environment,
        IReadOnlyDictionary<string, string?> settings,
        ICollection<ServiceDescriptor> registrations) =>
        CreateCore(environment, settings, null, registrations);

    private static WebApplicationFactory<Program> CreateCore(
        string environment,
        IReadOnlyDictionary<string, string?> settings,
        SyntheticOllamaTerminalHandler? terminal,
        ICollection<ServiceDescriptor>? registrations) =>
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
                    if (terminal is not null)
                    {
                        AddSyntheticConstructionOverride(services, terminal);
                    }
                });
            });

    internal static void AddSyntheticConstructionOverride(
        IServiceCollection services,
        SyntheticOllamaTerminalHandler terminal)
    {
        Assert.DoesNotContain(services,
            descriptor => descriptor.ServiceType == typeof(OllamaClientConstructionOverride));
        services.AddSingleton<OllamaClientConstructionOverride>(
            (authorize, quota) => new OllamaChatClient(authorize, quota, terminal.CreateHandler()));
    }

    internal static void RequireSyntheticClients(
        IServiceProvider services,
        SyntheticOllamaTerminalHandler terminal)
    {
        Assert.NotNull(services.GetRequiredService<OllamaClientConstructionOverride>());
        foreach (var key in AgentKeys)
        {
            var client = services.GetRequiredKeyedService<IChatClient>(key);
            Assert.IsType<UsageTrackingChatClient>(client);
            Assert.IsType<OllamaChatClient>(client.GetService(typeof(OllamaChatClient)));
        }
        Assert.Equal(AgentKeys.Length, terminal.ConstructionCount);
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
