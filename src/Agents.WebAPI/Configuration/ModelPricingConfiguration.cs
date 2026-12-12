using System.Globalization;
using Organization.Contracts.Financial;

namespace Agents.WebAPI.Configuration;

public static class ModelPricingConfiguration
{
    public const string SectionPath =
        "Financial:Pricing:Entries";

    public const string SnapshotSectionPath =
        "Financial:Pricing:Snapshots";

    public static IReadOnlyList<ModelPricing> Load(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var entries = configuration
            .GetSection(SectionPath)
            .GetChildren()
            .Select(ParseEntry)
            .ToArray();

        if (entries.Length == 0)
        {
            throw new InvalidOperationException(
                "At least one model pricing definition is required.");
        }

        return Array.AsReadOnly(entries);
    }

    public static IReadOnlyList<ModelPricingSnapshot> LoadSnapshots(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(SnapshotSectionPath);
        if (section.Value is not null)
        {
            throw Invalid(section, "Snapshots");
        }

        var entries = section.GetChildren()
            .Select(ParseSnapshot)
            .ToArray();

        var requiredValue = configuration["Financial:Pricing:RequireSnapshots"];
        if (requiredValue is not null)
        {
            if (!bool.TryParse(requiredValue, out var required))
            {
                throw Invalid(section, "RequireSnapshots");
            }

            if (!required)
            {
                throw Invalid(section, "RequireSnapshots");
            }
        }

        if (entries.Length == 0)
        {
            throw Invalid(section, "Snapshots");
        }

        return Array.AsReadOnly(entries);
    }

    private static ModelPricingSnapshot ParseSnapshot(
        IConfigurationSection section)
    {
        if (!Guid.TryParse(Required(section, "PricingId"), out var pricingId) ||
            pricingId == Guid.Empty)
        {
            throw Invalid(section, "PricingId");
        }

        var source = Required(section, "SourceReference");
        if (!Uri.TryCreate(source, UriKind.Absolute, out var sourceUri) ||
            sourceUri.Scheme != Uri.UriSchemeHttps)
        {
            throw Invalid(section, "SourceReference");
        }

        var cacheSection = section.GetSection("CacheWritePrices");
        if (cacheSection.Value is not null)
        {
            throw Invalid(section, "CacheWritePrices");
        }

        var cacheWrites = cacheSection
            .GetChildren()
            .Select(child => new KeyValuePair<CacheWriteRetention, decimal?>(
                ParseEnum<CacheWriteRetention>(child, child.Key),
                ExactDecimal(child, null)))
            .ToArray();

        return new ModelPricingSnapshot(
            pricingId,
            Required(section, "Provider"),
            Required(section, "Model"),
            Required(section, "ProcessingTier"),
            Required(section, "Region"),
            Required(section, "Currency"),
            RequiredDate(section, "EffectiveFrom"),
            OptionalDate(section, "EffectiveUntil"),
            OptionalDate(section, "ProviderEffectiveFrom"),
            RequiredNonNegativeLong(section, "MinimumInputTokens"),
            OptionalNonNegativeLong(section, "MaximumInputTokens"),
            OptionalNonNegativeLong(section, "MaximumSupportedInputTokens"),
            ExactDecimal(section, "InputPricePerMillionTokens"),
            section["CachedInputPricePerMillionTokens"] is null
                ? null : ExactDecimal(section, "CachedInputPricePerMillionTokens"),
            ExactDecimal(section, "OutputPricePerMillionTokens"),
            cacheWrites,
            ParseEnum<PricingBillingProfile>(section, Required(section, "BillingProfile")),
            ParseEnum<PricingRegionEligibility>(section, Required(section, "RegionEligibility")),
            ParseEnum<PricingAuthorization>(section, Required(section, "Authorization")),
            source,
            OptionalDate(section, "VerifiedAt"),
            section["ApprovedBy"],
            OptionalDate(section, "ApprovedAt"),
            section["ApprovalReference"]);
    }

    private static T ParseEnum<T>(IConfigurationSection section, string value)
        where T : struct, Enum
    {
        if (!Enum.TryParse<T>(value, out var result) ||
            !Enum.IsDefined(result) ||
            result.ToString() != value)
        {
            throw Invalid(section, value);
        }

        return result;
    }

    private static long RequiredNonNegativeLong(
        IConfigurationSection section, string key)
    {
        var value = Required(section, key);
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
        {
            throw Invalid(section, key);
        }

        return result;
    }

    private static long? OptionalNonNegativeLong(
        IConfigurationSection section, string key) =>
        section[key] is null ? null : RequiredNonNegativeLong(section, key);

    private static decimal ExactDecimal(IConfigurationSection section, string? key)
    {
        var value = key is null ? section.Value : section[key];
        if (string.IsNullOrEmpty(value) ||
            !decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var result) ||
            CanonicalDecimal(value) != CanonicalDecimal(result.ToString(CultureInfo.InvariantCulture)))
        {
            throw Invalid(section, key ?? section.Key);
        }

        return result;
    }

    private static string CanonicalDecimal(string value)
    {
        var negative = value.StartsWith("-", StringComparison.Ordinal);
        var unsigned = value.TrimStart('+', '-');
        var parts = unsigned.Split('.');
        var whole = parts[0].TrimStart('0');
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        if (whole.Length == 0)
        {
            whole = "0";
        }

        var normalized = fraction.Length == 0 ? whole : whole + "." + fraction;
        return negative && normalized != "0" ? "-" + normalized : normalized;
    }

    private static ModelPricing ParseEntry(
        IConfigurationSection section)
    {
        var pricingIdText = Required(section, "PricingId");

        if (!Guid.TryParse(pricingIdText, out var pricingId) ||
            pricingId == Guid.Empty)
        {
            throw Invalid(section, "PricingId");
        }

        var currency = Required(section, "Currency");

        if (!string.Equals(
                currency,
                "USD",
                StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid(section, "Currency");
        }

        var billingProfile =
            Required(section, "BillingProfile");

        if (billingProfile != "StandardTextTokens")
        {
            throw Invalid(section, "BillingProfile");
        }

        var source = Required(section, "SourceReference");

        if (!Uri.TryCreate(
                source,
                UriKind.Absolute,
                out var sourceUri) ||
            sourceUri.Scheme != Uri.UriSchemeHttps)
        {
            throw Invalid(section, "SourceReference");
        }

        var effectiveFrom =
            RequiredDate(section, "EffectiveFrom");

        var verifiedAt =
            RequiredDate(section, "VerifiedAt");

        var processingTier =
    Required(section, "ProcessingTier");

        if (!ProcessingTiers.IsSupported(processingTier))
        {
            throw Invalid(section, "ProcessingTier");
        }

        var approvedBy =
            Required(section, "ApprovedBy");

        var approvedAt =
            RequiredDate(section, "ApprovedAt");

        var approvalReference =
            Required(section, "ApprovalReference");

        var providerEffectiveFrom =
            OptionalDate(section, "ProviderEffectiveFrom");

        var maximumSupportedInputTokens =
            OptionalPositiveLong(
                section,
                "MaximumSupportedInputTokens");

        var requiresReconciliation =
            RequiredBoolean(
                section,
                "RequiresAdditionalBillingReconciliation");

        return new ModelPricing(
            PricingId: pricingId,
            Provider: Required(section, "Provider"),
            Model: Required(section, "Model"),
            Currency: currency.ToUpperInvariant(),
            InputPricePerMillionTokens:
                RequiredDecimal(
                    section,
                    "InputPricePerMillionTokens"),
            CachedInputPricePerMillionTokens:
                OptionalDecimal(
                    section,
                    "CachedInputPricePerMillionTokens"),
            OutputPricePerMillionTokens:
                RequiredDecimal(
                    section,
                    "OutputPricePerMillionTokens"),
            EffectiveFrom: effectiveFrom,
            SourceReference: source,
            VerifiedAt: verifiedAt,
            BillingProfile: billingProfile,
            ProcessingTier: processingTier,
            ProviderEffectiveFrom: providerEffectiveFrom,
            ApprovedBy: approvedBy,
            ApprovedAt: approvedAt,
            ApprovalReference: approvalReference,
            MaximumSupportedInputTokens: maximumSupportedInputTokens,
            RequiresAdditionalBillingReconciliation: requiresReconciliation);
    }

    private static string Required(
        IConfigurationSection section,
        string key)
    {
        var value = section[key];

        if (string.IsNullOrWhiteSpace(value))
        {
            throw Invalid(section, key);
        }

        return value;
    }

    private static decimal RequiredDecimal(
        IConfigurationSection section,
        string key)
    {
        var value = Required(section, key);

        if (!decimal.TryParse(
                value,
                NumberStyles.AllowDecimalPoint |
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var result))
        {
            throw Invalid(section, key);
        }

        return result;
    }

    private static decimal? OptionalDecimal(
        IConfigurationSection section,
        string key)
    {
        if (section[key] is null)
        {
            return null;
        }

        return RequiredDecimal(section, key);
    }

    private static DateTimeOffset RequiredDate(
        IConfigurationSection section,
        string key)
    {
        var value = Required(section, key);

        // Require an explicit UTC or offset designator.
        var hasOffset =
            value.EndsWith("Z", StringComparison.Ordinal) ||
            (value.Length >= 6 &&
             value[^6] is '+' or '-' &&
             value[^3] == ':');

        if (!hasOffset ||
            !DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var result))
        {
            throw Invalid(section, key);
        }

        return result;
    }

    private static InvalidOperationException Invalid(
        IConfigurationSection section,
        string key)
    {
        return new InvalidOperationException(
            $"Invalid pricing configuration: " +
            $"{section.Path}:{key}.");
    }

    private static DateTimeOffset? OptionalDate(
    IConfigurationSection section,
    string key)
    {
        return section[key] is null
            ? null
            : RequiredDate(section, key);
    }

    private static long? OptionalPositiveLong(
        IConfigurationSection section,
        string key)
    {
        if (section[key] is null)
        {
            return null;
        }

        if (!long.TryParse(
                section[key],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var result)
            || result <= 0)
        {
            throw Invalid(section, key);
        }

        return result;
    }

    private static bool RequiredBoolean(
        IConfigurationSection section,
        string key)
    {
        if (!bool.TryParse(
                Required(section, key),
                out var result))
        {
            throw Invalid(section, key);
        }

        return result;
    }
}