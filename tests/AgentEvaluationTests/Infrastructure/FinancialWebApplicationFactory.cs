using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace AgentEvaluationTests.Infrastructure;

public sealed class FinancialWebApplicationFactory
    : WebApplicationFactory<Program>
{
    public const string TestModel = "gpt-6-luna";

    public const string PricingPrefix =
        "Financial:Pricing:Entries:0:";

    internal ExternalProviderRequestGuard? RequestGuard { get; init; }

    private readonly string _environment;

    private readonly IReadOnlyDictionary<string, string?>
        _configurationOverrides;

    private static readonly string[] AgentRoles =
    [
        "CTO",
        "SRE",
        "SoftwareEngineer",
        "QAEngineer"
    ];

    public FinancialWebApplicationFactory(
        string environment = "Development",
        IReadOnlyDictionary<string, string?>?
            configurationOverrides = null)
    {
        _environment = environment;

        _configurationOverrides =
            configurationOverrides
            ?? new Dictionary<string, string?>();
    }

    protected override void ConfigureWebHost(
        IWebHostBuilder builder)
    {
        var settings = SyntheticIntegrationTestHost
            .CreateSettings(TestModel, "synthetic-test-key");

        foreach (var entry in _configurationOverrides)
        {
            if (entry.Key == "Financial:Pricing:Snapshots" && entry.Value is null)
            {
                foreach (var key in settings.Keys
                    .Where(key => key.StartsWith("Financial:Pricing:Snapshots", StringComparison.Ordinal))
                    .ToArray())
                {
                    settings.Remove(key);
                }
            }
            else
            {
                settings[entry.Key] = entry.Value;
            }
        }

        // Supply the existing eagerly accessed OpenAI
        // settings through the host configuration.
        builder.UseSetting(
            "OpenAI:Model",
            settings["OpenAI:Model"]);

        builder.UseSetting(
            "OpenAI:ApiKey",
            settings["OpenAI:ApiKey"]);

        SyntheticIntegrationTestHost.Configure(
            builder,
            _environment,
            settings,
            RequestGuard);

        builder.ConfigureTestServices(
            services =>
            {
                services.RemoveAll<IChatClient>();

                foreach (var role in AgentRoles)
                {
                    services.RemoveAllKeyed<IChatClient>(
                        role);

                    services.AddKeyedSingleton<IChatClient>(
                        role,
                        (_, _) =>
                            new Mock<IChatClient>(
                                MockBehavior.Strict)
                            .Object);
                }
                            });
                }
            }
