using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class RequestCostBoundCalculatorTests
{
    private static readonly DateTimeOffset EffectiveDate =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly RequestCostBoundCalculator _calculator =
        new();

    private static RequestCostBoundPolicy CreatePolicy()
    {
        return new RequestCostBoundPolicy(
            PolicyId: Guid.NewGuid(),
            Provider: "Mock",
            Model: "synthetic-model",
            RequestedProcessingTier: "Standard",
            Currency: "USD",
            MaximumSupportedInputTokens: 100_000,
            MaximumSupportedOutputTokens: 10_000,
            MaximumInputPricePerMillionTokens: 2.50m,
            MaximumOutputPricePerMillionTokens: 10.00m,
            MaximumAdditionalCostPerAttempt: 0.001m,
            MaximumSupportedAttempts: 3,
            BillingCoverageVerified: true,
            EffectiveFrom: EffectiveDate,
            ExpiresAt: EffectiveDate.AddYears(1),
            ApprovalReference: "SYNTHETIC-TEST-APPROVAL");
    }

    private static RequestCostBoundInput CreateInput()
    {
        return new RequestCostBoundInput(
            RequestId: Guid.NewGuid(),
            Provider: "Mock",
            Model: "synthetic-model",
            RequestedProcessingTier: "Standard",
            MaximumInputTokens: 1_000,
            MaximumOutputTokens: 500,
            MaximumAttempts: 1,
            InputLimitVerified: true,
            OutputLimitVerified: true,
            AttemptLimitVerified: true,
            RequestedAt: EffectiveDate.AddDays(1));
    }

    private static void AssertRejected(
        RequestCostBoundResult result,
        RequestCostBoundStatus expectedStatus)
    {
        Assert.Equal(expectedStatus, result.Status);
        Assert.False(result.IsBounded);

        Assert.Null(result.Currency);
        Assert.Null(result.MaximumInputCost);
        Assert.Null(result.MaximumOutputCost);
        Assert.Null(result.MaximumAdditionalCost);
        Assert.Null(result.MaximumTotalCost);

        Assert.False(
            string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public void BOUND_001_CalculatesSingleAttempt()
    {
        var input = CreateInput();
        var policy = CreatePolicy();

        var result = _calculator.Calculate(input, policy);

        Assert.True(result.IsBounded);
        Assert.Equal(
            RequestCostBoundStatus.Bounded,
            result.Status);

        Assert.Equal(input.RequestId, result.RequestId);
        Assert.Equal(policy.PolicyId, result.PolicyId);
        Assert.Equal("USD", result.Currency);

        Assert.Equal(0.0025m, result.MaximumInputCost);
        Assert.Equal(0.005m, result.MaximumOutputCost);
        Assert.Equal(0.001m, result.MaximumAdditionalCost);
        Assert.Equal(0.0085m, result.MaximumTotalCost);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void BOUND_002_IncludesAllProviderAttempts()
    {
        var input = CreateInput() with
        {
            MaximumAttempts = 3
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        Assert.True(result.IsBounded);
        Assert.Equal(0.0075m, result.MaximumInputCost);
        Assert.Equal(0.015m, result.MaximumOutputCost);
        Assert.Equal(0.003m, result.MaximumAdditionalCost);
        Assert.Equal(0.0255m, result.MaximumTotalCost);
    }

    [Fact]
    public void BOUND_003_RejectsMissingPolicy()
    {
        var result = _calculator.Calculate(
            CreateInput(),
            null);

        AssertRejected(
            result,
            RequestCostBoundStatus.MissingPolicy);

        Assert.Null(result.PolicyId);
    }

    [Fact]
    public void BOUND_004_RejectsIncompleteBillingCoverage()
    {
        var policy = CreatePolicy() with
        {
            BillingCoverageVerified = false
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.IncompleteBillingCoverage);
    }

    [Theory]
    [InlineData(null, 500, 1)]
    [InlineData(1000, null, 1)]
    [InlineData(1000, 500, null)]
    public void BOUND_005_RejectsUnknownLimits(
        int? inputTokens,
        int? outputTokens,
        int? attempts)
    {
        var input = CreateInput() with
        {
            MaximumInputTokens = inputTokens,
            MaximumOutputTokens = outputTokens,
            MaximumAttempts = attempts
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        AssertRejected(
            result,
            RequestCostBoundStatus.UnverifiedLimits);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void BOUND_006_RejectsUnverifiedLimits(
        bool inputVerified,
        bool outputVerified,
        bool attemptVerified)
    {
        var input = CreateInput() with
        {
            InputLimitVerified = inputVerified,
            OutputLimitVerified = outputVerified,
            AttemptLimitVerified = attemptVerified
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        AssertRejected(
            result,
            RequestCostBoundStatus.UnverifiedLimits);
    }

    [Theory]
    [InlineData(-1, 500, 1)]
    [InlineData(1000, -1, 1)]
    [InlineData(1000, 0, 1)]
    [InlineData(1000, 500, -1)]
    [InlineData(1000, 500, 0)]
    public void BOUND_007_RejectsInvalidLimits(
        int inputTokens,
        int outputTokens,
        int attempts)
    {
        var input = CreateInput() with
        {
            MaximumInputTokens = inputTokens,
            MaximumOutputTokens = outputTokens,
            MaximumAttempts = attempts
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        AssertRejected(
            result,
            RequestCostBoundStatus.InvalidRequest);
    }

    [Theory]
    [InlineData(100001, 500, 1)]
    [InlineData(1000, 10001, 1)]
    [InlineData(1000, 500, 4)]
    public void BOUND_008_RejectsExceededPolicyLimits(
        int inputTokens,
        int outputTokens,
        int attempts)
    {
        var input = CreateInput() with
        {
            MaximumInputTokens = inputTokens,
            MaximumOutputTokens = outputTokens,
            MaximumAttempts = attempts
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Theory]
    [InlineData("Other", "synthetic-model", "Standard")]
    [InlineData("Mock", "other-model", "Standard")]
    [InlineData("Mock", "synthetic-model", "Fast")]
    [InlineData("Mock", "synthetic-model", "standard")]
    public void BOUND_009_RejectsPolicyMismatch(
        string provider,
        string model,
        string tier)
    {
        var input = CreateInput() with
        {
            Provider = provider,
            Model = model,
            RequestedProcessingTier = tier
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_010_RejectsFuturePolicy()
    {
        var input = CreateInput() with
        {
            RequestedAt = EffectiveDate.AddTicks(-1)
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_011_RejectsExpiredPolicy()
    {
        var policy = CreatePolicy();

        var input = CreateInput() with
        {
            RequestedAt = policy.ExpiresAt
        };

        var result = _calculator.Calculate(input, policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_012_AcceptsEffectiveDateBoundary()
    {
        var input = CreateInput() with
        {
            RequestedAt = EffectiveDate
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        Assert.True(result.IsBounded);
    }

    [Fact]
    public void BOUND_013_AcceptsMaximumPolicyLimits()
    {
        var policy = CreatePolicy();

        var input = CreateInput() with
        {
            MaximumInputTokens =
                policy.MaximumSupportedInputTokens,

            MaximumOutputTokens =
                policy.MaximumSupportedOutputTokens,

            MaximumAttempts =
                policy.MaximumSupportedAttempts
        };

        var result = _calculator.Calculate(input, policy);

        Assert.True(result.IsBounded);
        Assert.Equal(1.053m, result.MaximumTotalCost);
    }

    [Fact]
    public void BOUND_014_SupportsExplicitZeroCost()
    {
        var policy = CreatePolicy() with
        {
            MaximumInputPricePerMillionTokens = 0m,
            MaximumOutputPricePerMillionTokens = 0m,
            MaximumAdditionalCostPerAttempt = 0m
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        Assert.True(result.IsBounded);
        Assert.Equal(0m, result.MaximumTotalCost);
    }

    [Fact]
    public void BOUND_015_RejectsUnsupportedCurrency()
    {
        var policy = CreatePolicy() with
        {
            Currency = "EUR"
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_016_RejectsNegativeRate()
    {
        var policy = CreatePolicy() with
        {
            MaximumInputPricePerMillionTokens = -1m
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_017_RejectsMissingApprovalReference()
    {
        var policy = CreatePolicy() with
        {
            ApprovalReference = ""
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_018_RejectsUnsafeArithmeticRange()
    {
        var policy = CreatePolicy() with
        {
            MaximumInputPricePerMillionTokens =
                decimal.MaxValue
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_019_PreservesSmallestSupportedCost()
    {
        var policy = CreatePolicy() with
        {
            MaximumInputPricePerMillionTokens = 0.000001m,
            MaximumOutputPricePerMillionTokens = 0m,
            MaximumAdditionalCostPerAttempt = 0m
        };

        var input = CreateInput() with
        {
            MaximumInputTokens = 1,
            MaximumOutputTokens = 1
        };

        var result = _calculator.Calculate(input, policy);

        Assert.True(result.IsBounded);

        Assert.Equal(
            0.000000000001m,
            result.MaximumTotalCost);
    }

    [Fact]
    public void BOUND_020_RejectsEmptyRequestIdentity()
    {
        var input = CreateInput() with
        {
            RequestId = Guid.Empty
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        AssertRejected(
            result,
            RequestCostBoundStatus.InvalidRequest);
    }

    [Fact]
    public void BOUND_021_RejectsUnsupportedRatePrecision()
    {
        var policy = CreatePolicy() with
        {
            MaximumInputPricePerMillionTokens =
                0.0000001m
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_022_ProducesDeterministicResults()
    {
        var input = CreateInput();
        var policy = CreatePolicy();

        var first = _calculator.Calculate(input, policy);
        var second = _calculator.Calculate(input, policy);

        Assert.Equal(first, second);
    }

    [Fact]
    public void BOUND_024_CalculatesAbsoluteMaximumDomain()
    {
        var policy = CreatePolicy() with
        {
            MaximumSupportedInputTokens = 1_000_000_000,
            MaximumSupportedOutputTokens = 1_000_000_000,
            MaximumSupportedAttempts = 100,
            MaximumInputPricePerMillionTokens = 1_000_000m,
            MaximumOutputPricePerMillionTokens = 1_000_000m,
            MaximumAdditionalCostPerAttempt = 1_000_000m
        };

        var input = CreateInput() with
        {
            MaximumInputTokens = 1_000_000_000,
            MaximumOutputTokens = 1_000_000_000,
            MaximumAttempts = 100
        };

        var result = _calculator.Calculate(input, policy);

        Assert.True(result.IsBounded);

        Assert.Equal(
            100_000_000_000m,
            result.MaximumInputCost);

        Assert.Equal(
            100_000_000_000m,
            result.MaximumOutputCost);

        Assert.Equal(
            100_000_000m,
            result.MaximumAdditionalCost);

        Assert.Equal(
            200_100_000_000m,
            result.MaximumTotalCost);
    }

    [Fact]
    public void BOUND_025_PreservesLargeFractionalCosts()
    {
        var policy = CreatePolicy() with
        {
            MaximumSupportedInputTokens = 1_000_000_000,
            MaximumSupportedAttempts = 100,
            MaximumInputPricePerMillionTokens =
                999_999.999999m,
            MaximumOutputPricePerMillionTokens = 0m,
            MaximumAdditionalCostPerAttempt = 0m
        };

        var input = CreateInput() with
        {
            MaximumInputTokens = 999_999_999,
            MaximumAttempts = 100
        };

        var result = _calculator.Calculate(input, policy);

        Assert.True(result.IsBounded);

        Assert.Equal(
            99_999_999_899.9000000001m,
            result.MaximumTotalCost);
    }

    [Fact]
    public void BOUND_026_AllowsVerifiedZeroInputTokens()
    {
        var input = CreateInput() with
        {
            MaximumInputTokens = 0
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        Assert.True(result.IsBounded);
        Assert.Equal(0m, result.MaximumInputCost);
        Assert.Equal(0.006m, result.MaximumTotalCost);
    }

    [Fact]
    public void BOUND_027_MatchesProviderIgnoringCase()
    {
        var input = CreateInput() with
        {
            Provider = "mock"
        };

        var result = _calculator.Calculate(
            input,
            CreatePolicy());

        Assert.True(result.IsBounded);
    }

    [Fact]
    public void BOUND_028_RejectsInvalidPolicyDates()
    {
        var policy = CreatePolicy() with
        {
            ExpiresAt = EffectiveDate
        };

        var result = _calculator.Calculate(
            CreateInput(),
            policy);

        AssertRejected(
            result,
            RequestCostBoundStatus.UnsupportedRequest);
    }

    [Fact]
    public void BOUND_029_RejectsNullInput()
    {
        Assert.Throws<ArgumentNullException>(() =>
            _calculator.Calculate(null!, CreatePolicy()));
    }
}