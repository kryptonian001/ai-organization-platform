using System.Globalization;
using Organization.Contracts.Financial;

namespace Agents.WebAPI.Configuration;

public static class InputTokenEstimationPolicyConfiguration
{
    private const string SectionName =
        "Security:InputTokenEstimationPolicy";

    public static InputTokenEstimationPolicy Load(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(SectionName);

        if (!section.Exists())
        {
            throw new InvalidOperationException(
                "Input-token estimation policy is missing.");
        }

        var modeValue = Required(section, "Mode");

        if (modeValue != nameof(InputTokenAssessmentMode.VerifiedOnly) &&
            modeValue != nameof(InputTokenAssessmentMode.AllowEstimates))
        {
            throw new InvalidOperationException(
                "Invalid input-token assessment mode.");
        }

        var mode = modeValue == nameof(InputTokenAssessmentMode.AllowEstimates)
            ? InputTokenAssessmentMode.AllowEstimates
            : InputTokenAssessmentMode.VerifiedOnly;

        var safetyPercentage = RequiredInteger(
            section,
            "SafetyPercentage");

        if (safetyPercentage < 100 || safetyPercentage > 400)
        {
            throw new InvalidOperationException(
                "SafetyPercentage is outside the approved range.");
        }

        var framingAllowanceTokens = RequiredInteger(
            section,
            "FramingAllowanceTokens");

        if (framingAllowanceTokens < 256 ||
            framingAllowanceTokens > 4096)
        {
            throw new InvalidOperationException(
                "FramingAllowanceTokens is outside the approved range.");
        }

        if (mode == InputTokenAssessmentMode.AllowEstimates)
        {
            throw new InvalidOperationException(
                "Estimated input-token authorization requires implemented monetary reservation enforcement.");
        }

        return new InputTokenEstimationPolicy(
            mode,
            safetyPercentage,
            framingAllowanceTokens);
    }

    private static string Required(
        IConfiguration section,
        string key)
    {
        var value = section[key];

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Missing input-token estimation policy setting: {key}");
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
}
