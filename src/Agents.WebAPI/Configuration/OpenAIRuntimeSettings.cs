using Organization.Contracts.Financial;

namespace Agents.WebAPI.Configuration;

public sealed class OpenAIRuntimeSettings
{
    private const string AuthorizedModel = "gpt-6-luna";

    private OpenAIRuntimeSettings(
        string model,
        string apiKey,
        string processingTier)
    {
        Model = model;
        ApiKey = apiKey;
        ProcessingTier = processingTier;
    }

    public string Model { get; }

    public string ApiKey { get; }

    public string ProcessingTier { get; }

    public static OpenAIRuntimeSettings Load(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var model = Required(
            configuration, "OpenAI:Model");

        var apiKey = Required(
            configuration, "OpenAI:ApiKey");

        var tier = Required(
            configuration, "OpenAI:ProcessingTier");

        if (!string.Equals(model, AuthorizedModel, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Only the OpenAI model 'gpt-6-luna' is authorized.");
        }

        if (tier != ProcessingTiers.Standard)
        {
            throw new InvalidOperationException(
                "Only Standard OpenAI processing is authorized.");
        }

        return new OpenAIRuntimeSettings(
            model,
            apiKey,
            tier);
    }

    private static string Required(
        IConfiguration configuration,
        string key)
    {
        var value = configuration[key];

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Missing configuration: {key}");
        }

        return value;
    }
}