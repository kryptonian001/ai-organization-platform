using System.Globalization;
using System.Text;
using AI.OpenAI.Financial;
using Agents.WebAPI.Configuration;
using Microsoft.Extensions.Configuration;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class InputTokenEstimationPolicyTests
{
    [Fact]
    public void AssessmentEnumPreservesExistingValuesAndAddsEstimated()
    {
        Assert.Equal(0, (int)InputTokenBoundStatus.Unverified);
        Assert.Equal(1, (int)InputTokenBoundStatus.Verified);
        Assert.Equal(2, (int)InputTokenBoundStatus.Unsupported);
        Assert.Equal(3, (int)InputTokenBoundStatus.Invalid);
        Assert.Equal(4, (int)InputTokenBoundStatus.Estimated);
    }

    [Fact]
    public void ValidVerifiedAssessmentIsAccepted()
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Verified, 1024, "Strategy", "Evidence", null);
        Assert.True(bound.IsVerified);
        Assert.False(bound.IsEstimated);
    }

    [Fact]
    public void ValidEstimatedAssessmentIsAccepted()
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", "Evidence", null, 1024);
        Assert.True(bound.IsEstimated);
        Assert.False(bound.IsVerified);
    }

    [Fact]
    public void VerifiedNullZeroAndNegativeCountsAreRejected()
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Verified, null, "Strategy", "Evidence", null).IsVerified);
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Verified, 0, "Strategy", "Evidence", null).IsVerified);
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Verified, -1, "Strategy", "Evidence", null).IsVerified);
    }

    [Fact]
    public void EstimatedNullZeroAndNegativeCountsAreRejected()
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", "Evidence", null, null).IsEstimated);
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", "Evidence", null, 0).IsEstimated);
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", "Evidence", null, -1).IsEstimated);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void VerifiedMissingStrategyIsRejected(string? strategy)
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Verified, 1024, strategy!, "Evidence", null).IsVerified);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void EstimatedMissingStrategyIsRejected(string? strategy)
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Estimated, null, strategy!, "Evidence", null, 1024).IsEstimated);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void VerifiedMissingEvidenceIsRejected(string? evidence)
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Verified, 1024, "Strategy", evidence, null).IsVerified);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void EstimatedMissingEvidenceIsRejected(string? evidence)
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", evidence, null, 1024).IsEstimated);
    }

    [Fact]
    public void VerifiedWithEstimateIsRejected()
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Verified, 1024, "Strategy", "Evidence", null, 2048).IsVerified);
    }

    [Fact]
    public void EstimatedWithMaximumIsRejected()
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Estimated, 1024, "Strategy", "Evidence", null, 2048).IsEstimated);
    }

    [Fact]
    public void RejectionReasonRejectsSuccessfulAssessments()
    {
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Verified, 1024, "Strategy", "Evidence", "Rejected").IsVerified);
        Assert.False(new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", "Evidence", "Rejected", 1024).IsEstimated);
    }

    [Theory]
    [InlineData((InputTokenBoundStatus)99)]
    public void UndefinedStatusIsNotAccepted(InputTokenBoundStatus status)
    {
        Assert.False(new InputTokenBound(status, 1024, "Strategy", "Evidence", null).IsVerified);
        Assert.False(new InputTokenBound(status, null, "Strategy", "Evidence", null, 1024).IsEstimated);
    }

    [Theory]
    [InlineData(InputTokenAssessmentMode.VerifiedOnly, 100, 256)]
    [InlineData(InputTokenAssessmentMode.VerifiedOnly, 400, 4096)]
    [InlineData(InputTokenAssessmentMode.AllowEstimates, 125, 256)]
    public void ApprovedPolicyBoundariesLoad(InputTokenAssessmentMode mode, int safety, int framing)
    {
        var policy = new InputTokenEstimationPolicy(mode, safety, framing);
        Assert.Equal(mode, policy.Mode);
        Assert.Equal(safety, policy.SafetyPercentage);
        Assert.Equal(framing, policy.FramingAllowanceTokens);
    }

    [Theory]
    [InlineData(99, 256)]
    [InlineData(401, 256)]
    [InlineData(125, 255)]
    [InlineData(125, 4097)]
    public void InvalidPolicyRangesAreRejected(int safety, int framing)
    {
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() =>
            new InputTokenEstimationPolicy(InputTokenAssessmentMode.VerifiedOnly, safety, framing));
    }

    [Fact]
    public void UndefinedPolicyModeIsRejected()
    {
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() =>
            new InputTokenEstimationPolicy((InputTokenAssessmentMode)99, 125, 256));
    }
}

public sealed class OpenAIInputTokenEstimationTests
{
    private static readonly InputTokenEstimationPolicy Default =
        new(InputTokenAssessmentMode.VerifiedOnly, 125, 256);

    [Theory]
    [InlineData("OpenAI", "gpt-5", false)]
    [InlineData("openai", "gpt-6-luna", false)]
    [InlineData("OLLama", "gpt-6-luna", false)]
    [InlineData("OpenAI", "GPT-6-luna", false)]
    [InlineData("OpenAI", "gpt-6-luna", true)]
    public void ProviderAndModelIdentityIsExact(string provider, string model, bool supported)
    {
        var calculator = new OpenAIInputTokenBoundCalculator(Default);
        var result = calculator.Calculate(provider, model, new byte[] { 1 });
        Assert.Equal(supported ? InputTokenBoundStatus.Estimated : InputTokenBoundStatus.Unsupported, result.Status);
    }

    [Fact]
    public void EmptyPayloadIsInvalid()
    {
        var calculator = new OpenAIInputTokenBoundCalculator(Default);
        Assert.Equal(InputTokenBoundStatus.Invalid,
            calculator.Calculate("OpenAI", "gpt-6-luna", ReadOnlyMemory<byte>.Empty).Status);
    }

    [Theory]
    [InlineData(1, 258)]
    [InlineData(100, 381)]
    [InlineData(1024, 1536)]
    [InlineData(4096, 5376)]
    [InlineData(8192, 10496)]
    [InlineData(12288, 15616)]
    [InlineData(12902, 16384)]
    [InlineData(12903, 16385)]
    [InlineData(16384, 20736)]
    public void RequiredDefaultArithmeticMatches(int bytes, long expected)
    {
        var calculator = new OpenAIInputTokenBoundCalculator(Default);
        var payload = new byte[bytes];
        var result = calculator.Calculate("OpenAI", "gpt-6-luna", payload);
        Assert.True(result.IsEstimated);
        Assert.Equal(expected, result.EstimatedInputTokens);
        Assert.Null(result.MaximumInputTokens);
        Assert.Equal("OpenAI.ChatCompletions.Utf8Bytes.v1", result.Strategy);
        Assert.Equal("FIN-BOUND-002E-B:ADR-EST-001", result.EvidenceReference);
    }

    [Theory]
    [InlineData("ASCII")]
    [InlineData("multibyte: €")]
    [InlineData("\\u0041\\u20ac")]
    [InlineData("class Person { string Name; }")]
    [InlineData("{\"type\":\"object\",\"properties\":{}}")]
    [InlineData("{\"response_format\":{\"type\":\"json_schema\"}}")]
    [InlineData("{\"tool_calls\":[{\"arguments\":\"{}\"}]}")]
    [InlineData("{\"tool_result\":\"completed\"}")]
    public void SerializedUtf8ContentUsesLengthAsAWhole(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var scaled = checked((long)bytes.Length * 125);
        var expected = ((scaled + 99L) / 100L) + 256L;
        var calculator = new OpenAIInputTokenBoundCalculator(Default);
        var result = calculator.Calculate("OpenAI", "gpt-6-luna", bytes);
        Assert.True(result.IsEstimated);
        Assert.Equal(expected, result.EstimatedInputTokens);
    }

    [Theory]
    [InlineData(100, 256, 356)]
    [InlineData(125, 256, 381)]
    [InlineData(400, 4096, 4496)]
    [InlineData(100, 4096, 4196)]
    public void ConfiguredSafetyAndFramingAreAppliedOnce(int safety, int framing, long expected)
    {
        var policy = new InputTokenEstimationPolicy(InputTokenAssessmentMode.VerifiedOnly, safety, framing);
        var result = new OpenAIInputTokenBoundCalculator(policy).Calculate(
            "OpenAI", "gpt-6-luna", new byte[100]);
        Assert.True(result.IsEstimated);
        Assert.Equal(expected, result.EstimatedInputTokens);
    }

    [Fact]
    public void MaximumApprovedPayloadDoesNotOverflow()
    {
        var policy = new InputTokenEstimationPolicy(InputTokenAssessmentMode.VerifiedOnly, 400, 4096);
        var payload = new byte[4 * 1024 * 1024];
        var result = new OpenAIInputTokenBoundCalculator(policy).Calculate("OpenAI", "gpt-6-luna", payload);
        Assert.True(result.IsEstimated);
    }

    [Fact]
    public void OverflowExceptionIsDocumentedAsUnreachableUnderApprovedRanges()
    {
        Assert.True((long)(4 * 1024 * 1024) * 400 < long.MaxValue);
    }
}

public sealed class InputTokenEstimationConfigurationTests
{
    private const string Prefix = "Security:InputTokenEstimationPolicy";

    private static IConfiguration Valid()
    {
        return new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [Prefix + ":Mode"] = "VerifiedOnly",
            [Prefix + ":SafetyPercentage"] = "125",
            [Prefix + ":FramingAllowanceTokens"] = "256"
        }).Build();
    }

    [Fact]
    public void MissingSectionIsRejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            InputTokenEstimationPolicyConfiguration.Load(new ConfigurationBuilder().Build()));
    }

    [Theory]
    [InlineData("Mode")]
    [InlineData("SafetyPercentage")]
    [InlineData("FramingAllowanceTokens")]
    public void MissingSettingIsRejected(string setting)
    {
        var configuration = new Dictionary<string, string?>
        {
            [Prefix + ":Mode"] = "VerifiedOnly",
            [Prefix + ":SafetyPercentage"] = "125",
            [Prefix + ":FramingAllowanceTokens"] = "256"
        };
        configuration.Remove(Prefix + ":" + setting);
        var built = new ConfigurationBuilder().AddInMemoryCollection(configuration).Build();
        Assert.Throws<InvalidOperationException>(() =>
            InputTokenEstimationPolicyConfiguration.Load(built));
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("verifiedonly")]
    [InlineData("ALLOWESTIMATES")]
    [InlineData("Allow Estimates")]
    public void InvalidModeIsRejected(string mode)
    {
        var configuration = Valid();
        configuration[Prefix + ":Mode"] = mode;
        Assert.Throws<InvalidOperationException>(() =>
            InputTokenEstimationPolicyConfiguration.Load(configuration));
    }

    [Theory]
    [InlineData("99")]
    [InlineData("401")]
    [InlineData("invalid")]
    [InlineData("125.5")]
    [InlineData(" 125")]
    public void InvalidSafetyIsRejected(string value)
    {
        var configuration = Valid();
        configuration[Prefix + ":SafetyPercentage"] = value;
        Assert.Throws<InvalidOperationException>(() =>
            InputTokenEstimationPolicyConfiguration.Load(configuration));
    }

    [Theory]
    [InlineData("255")]
    [InlineData("4097")]
    [InlineData("invalid")]
    [InlineData("256.5")]
    [InlineData(" 256")]
    public void InvalidFramingIsRejected(string value)
    {
        var configuration = Valid();
        configuration[Prefix + ":FramingAllowanceTokens"] = value;
        Assert.Throws<InvalidOperationException>(() =>
            InputTokenEstimationPolicyConfiguration.Load(configuration));
    }

    [Theory]
    [InlineData("100", "256")]
    [InlineData("400", "4096")]
    [InlineData("125", "256")]
    public void ApprovedBoundaryValuesLoad(string safety, string framing)
    {
        var configuration = Valid();
        configuration[Prefix + ":SafetyPercentage"] = safety;
        configuration[Prefix + ":FramingAllowanceTokens"] = framing;
        var policy = InputTokenEstimationPolicyConfiguration.Load(configuration);
        Assert.Equal(InputTokenAssessmentMode.VerifiedOnly, policy.Mode);
        Assert.Equal(int.Parse(safety, CultureInfo.InvariantCulture), policy.SafetyPercentage);
        Assert.Equal(int.Parse(framing, CultureInfo.InvariantCulture), policy.FramingAllowanceTokens);
    }

    [Fact]
    public void AllowEstimatesStartupIsRejectedWithRequiredReason()
    {
        var configuration = Valid();
        configuration[Prefix + ":Mode"] = "AllowEstimates";
        var error = Assert.Throws<InvalidOperationException>(() =>
            InputTokenEstimationPolicyConfiguration.Load(configuration));
        Assert.Equal("Estimated input-token authorization requires implemented monetary reservation enforcement.", error.Message);
    }

    [Fact]
    public void ImmutablePolicySurvivesConfigurationMutation()
    {
        var configuration = Valid();
        var policy = InputTokenEstimationPolicyConfiguration.Load(configuration);
        configuration[Prefix + ":SafetyPercentage"] = "400";
        Assert.Equal(125, policy.SafetyPercentage);
    }
}
