using System.Globalization;
using Organization.Contracts.Security;

namespace Agents.WebAPI.Configuration;

public static class ProviderRequestPolicyConfiguration
{
    private const string SectionName =
        "Security:ProviderRequestPolicy";

    private const int ApprovedMaximumInputTokens = 16_384;
    private const int ApprovedMaximumOutputTokens = 2048;

    private const int ApprovedMaximumLifetimeSeconds = 120;

    public static ProviderRequestPolicy Load(
        IConfiguration configuration,
        OpenAIRuntimeSettings runtimeSettings)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(runtimeSettings);

        var section = configuration.GetSection(SectionName);

        if (!section.Exists())
        {
            throw new InvalidOperationException(
                "Trusted provider request policy is missing.");
        }

        var provider = Required(section, "Provider");
        var model = Required(section, "Model");
        var tier = Required(section, "ProcessingTier");

        var maximumInputTokens = RequiredInteger(
            section,
            "MaximumInputTokens");

        var maximumOutputTokens = RequiredInteger(
            section,
            "MaximumOutputTokens");

        Require(
            maximumInputTokens > 0 &&
            maximumInputTokens <= ApprovedMaximumInputTokens,
            "The configured input-token limit is not approved.");

        var lifetimeSeconds = RequiredInteger(
            section,
            "MaximumAuthorizationLifetimeSeconds");

        var allowStreaming = RequiredBoolean(
            section,
            "AllowStreaming");

        var allowNonStreaming = RequiredBoolean(
            section,
            "AllowNonStreaming");

        Require(
            provider == "OpenAI",
            "The configured provider is not approved.");

        Require(
            model == runtimeSettings.Model,
            "Policy model does not match runtime configuration.");

        Require(
            tier == runtimeSettings.ProcessingTier,
            "Policy tier does not match runtime configuration.");

        Require(
            maximumOutputTokens > 0 &&
            maximumOutputTokens <=
                ApprovedMaximumOutputTokens,
            "The configured output-token limit is not approved.");

        Require(
            lifetimeSeconds > 0 &&
            lifetimeSeconds <=
                ApprovedMaximumLifetimeSeconds,
            "The configured authorization lifetime is not approved.");

        Require(
            allowStreaming || allowNonStreaming,
            "At least one execution mode must be permitted.");

        return new ProviderRequestPolicy(
            provider,
            model,
            tier,
            maximumOutputTokens,
            TimeSpan.FromSeconds(lifetimeSeconds),
            allowStreaming,
            allowNonStreaming,
            maximumInputTokens);
    }

    private static string Required(
        IConfiguration section,
        string key)
    {
        var value = section[key];

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Missing provider request policy setting: {key}");
        }

        return value;
    }

    private static int RequiredInteger(
        IConfiguration section,
        string key)
    {
        var value = Required(section, key);

        if (!int.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var result))
        {
            throw new InvalidOperationException(
                $"Invalid integer policy setting: {key}");
        }

        return result;
    }

    private static bool RequiredBoolean(
        IConfiguration section,
        string key)
    {
        var value = Required(section, key);

        if (!bool.TryParse(value, out var result))
        {
            throw new InvalidOperationException(
                $"Invalid Boolean policy setting: {key}");
        }

        return result;
    }

    private static void Require(
        bool condition,
        string reason)
    {
        if (!condition)
        {
            throw new InvalidOperationException(reason);
        }
    }
}