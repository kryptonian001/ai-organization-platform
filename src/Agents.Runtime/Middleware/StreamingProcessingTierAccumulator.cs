namespace Agents.Runtime.Middleware;

public sealed class StreamingProcessingTierAccumulator
{
    private string? _tier;

    public bool IsAmbiguous { get; private set; }

    public string? ProcessingTier =>
        IsAmbiguous
            ? "Unsupported:ConflictingResponseTiers"
            : _tier;

    public void Add(string? tier)
    {
        if (string.IsNullOrWhiteSpace(tier)
            || IsAmbiguous)
        {
            return;
        }

        if (_tier is null)
        {
            _tier = tier;
            return;
        }

        if (!string.Equals(
                _tier,
                tier,
                StringComparison.Ordinal))
        {
            IsAmbiguous = true;
        }
    }
}