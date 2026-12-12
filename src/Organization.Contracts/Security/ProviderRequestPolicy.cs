namespace Organization.Contracts.Security;

public sealed class ProviderRequestPolicy
{
    public string Provider { get; }
    public string Model { get; }
    public string ProcessingTier { get; }

    public int MaximumInputTokens { get; }
    public int MaximumOutputTokens { get; }

    public TimeSpan MaximumAuthorizationLifetime { get; }

    public bool AllowStreaming { get; }
    public bool AllowNonStreaming { get; }

    public ProviderRequestPolicy(
        string provider,
        string model,
        string processingTier,
        int maximumOutputTokens,
        TimeSpan maximumAuthorizationLifetime,
        bool allowStreaming,
        bool allowNonStreaming, 
        int maximumInputTokens)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(processingTier);

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(
            maximumInputTokens);

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(
            maximumOutputTokens);

        if (maximumAuthorizationLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumAuthorizationLifetime));
        }

        if (!allowStreaming && !allowNonStreaming)
        {
            throw new ArgumentException(
                "At least one request execution mode must be permitted.");
        }

        Provider = provider;
        Model = model;
        ProcessingTier = processingTier;
        MaximumInputTokens = maximumInputTokens;
        MaximumOutputTokens = maximumOutputTokens;
        MaximumAuthorizationLifetime = maximumAuthorizationLifetime;

        AllowStreaming = allowStreaming;
        AllowNonStreaming = allowNonStreaming;
    }
}