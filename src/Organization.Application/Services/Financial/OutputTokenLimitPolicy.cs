namespace Organization.Application.Services.Financial;

public sealed class OutputTokenLimitPolicy
{
    public int MaximumOutputTokens { get; }

    public OutputTokenLimitPolicy(int maximumOutputTokens)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(
            maximumOutputTokens);

        MaximumOutputTokens = maximumOutputTokens;
    }

    public int Resolve(int? requestedMaximumOutputTokens)
    {
        if (requestedMaximumOutputTokens is null)
        {
            return MaximumOutputTokens;
        }

        var requested = requestedMaximumOutputTokens.Value;

        if (requested <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedMaximumOutputTokens),
                requested,
                "The requested output token limit must be positive.");
        }

        if (requested > MaximumOutputTokens)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedMaximumOutputTokens),
                requested,
                "The requested output token limit exceeds " +
                "the host-authorized maximum.");
        }

        return requested;
    }
}
