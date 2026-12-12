namespace Organization.Contracts.Financial;

public sealed class InputTokenEstimationPolicy
{
    public InputTokenEstimationPolicy(
        InputTokenAssessmentMode mode,
        int safetyPercentage,
        int framingAllowanceTokens)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(mode));
        }

        if (safetyPercentage < 100 || safetyPercentage > 400)
        {
            throw new ArgumentOutOfRangeException(
                nameof(safetyPercentage));
        }

        if (framingAllowanceTokens < 256 ||
            framingAllowanceTokens > 4096)
        {
            throw new ArgumentOutOfRangeException(
                nameof(framingAllowanceTokens));
        }

        Mode = mode;
        SafetyPercentage = safetyPercentage;
        FramingAllowanceTokens = framingAllowanceTokens;
    }

    public InputTokenAssessmentMode Mode { get; }

    public int SafetyPercentage { get; }

    public int FramingAllowanceTokens { get; }
}
