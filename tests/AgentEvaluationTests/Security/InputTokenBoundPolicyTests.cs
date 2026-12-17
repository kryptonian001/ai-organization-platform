using AgentEvaluationTests.Infrastructure;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class InputTokenBoundPolicyTests
{
    private static readonly byte[] Payload =
        """{"model":"gpt-6-luna"}"""u8.ToArray();

    private static ProviderRequestAuthorization
        CreateAuthorization(
            string provider = "OpenAI",
            string model = "gpt-6-luna")
    {
        var now = DateTimeOffset.UtcNow;

        return new ProviderRequestAuthorization(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            "CTO",
            provider,
            model,
            "Standard",
            2048,
            false,
            now,
            now.AddMinutes(1),
            now);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1024)]
    [InlineData(16383)]
    [InlineData(16384)]
    public void INPUT_001_AcceptsVerifiedBounds(
        long inputTokens)
    {
        var evaluator =
            SyntheticRequestPolicy
                .CreateInputBoundEvaluator(
                    syntheticInputTokens: inputTokens);

        var result = evaluator.Validate(
            CreateAuthorization(),
            Payload);

        Assert.Equal(inputTokens, result);
    }

    [Theory]
    [InlineData(16385L)]
    [InlineData(long.MaxValue)]
    public void INPUT_002_RejectsExcessiveBounds(
        long inputTokens)
    {
        var evaluator =
            SyntheticRequestPolicy
                .CreateInputBoundEvaluator(
                    syntheticInputTokens: inputTokens);

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(),
                Payload));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void INPUT_003_RejectsInvalidBounds(
        long inputTokens)
    {
        var evaluator =
            SyntheticRequestPolicy
                .CreateInputBoundEvaluator(
                    syntheticInputTokens: inputTokens);

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(),
                Payload));
    }

    [Theory]
    [InlineData(InputTokenBoundStatus.Unverified)]
    [InlineData(InputTokenBoundStatus.Unsupported)]
    [InlineData(InputTokenBoundStatus.Invalid)]
    [InlineData((InputTokenBoundStatus)999)]
    public void INPUT_004_RejectsUnverifiedStatuses(
        InputTokenBoundStatus status)
    {
        var calculator =
            new Mock<IInputTokenBoundCalculator>();

        calculator.Setup(x => x.Calculate(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<ReadOnlyMemory<byte>>()))
            .Returns(new InputTokenBound(
                status,
                1024,
                "Synthetic",
                "SyntheticEvidence",
                null));

        var evaluator =
            new InputTokenBoundPolicyEvaluator(
                SyntheticRequestPolicy.Create(),
                calculator.Object,
                SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(),
                Payload));
    }

    [Fact]
    public void INPUT_005_RejectsMissingCount()
    {
        var calculator =
            new Mock<IInputTokenBoundCalculator>();

        calculator.Setup(x => x.Calculate(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<ReadOnlyMemory<byte>>()))
            .Returns(new InputTokenBound(
                InputTokenBoundStatus.Verified,
                null,
                "Synthetic",
                "SyntheticEvidence",
                null));

        var evaluator =
            new InputTokenBoundPolicyEvaluator(
                SyntheticRequestPolicy.Create(),
                calculator.Object,
                SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(),
                Payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void INPUT_006_RejectsMissingEvidence(
        string? evidence)
    {
        var calculator =
            new Mock<IInputTokenBoundCalculator>();

        calculator.Setup(x => x.Calculate(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<ReadOnlyMemory<byte>>()))
            .Returns(new InputTokenBound(
                InputTokenBoundStatus.Verified,
                1024,
                "Synthetic",
                evidence,
                null));

        var evaluator =
            new InputTokenBoundPolicyEvaluator(
                SyntheticRequestPolicy.Create(),
                calculator.Object,
                SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(),
                Payload));
    }

    [Fact]
    public void INPUT_011_RejectsNullCalculatorResult()
    {
        var calculator = new Mock<IInputTokenBoundCalculator>();
        calculator.Setup(x => x.Calculate(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>()))
            .Returns((InputTokenBound)null!);
        var evaluator = new InputTokenBoundPolicyEvaluator(
            SyntheticRequestPolicy.Create(),
            calculator.Object,
            SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(CreateAuthorization(), Payload));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void INPUT_012_RejectsMissingStrategy(string? strategy)
    {
        var calculator = new Mock<IInputTokenBoundCalculator>();
        calculator.Setup(x => x.Calculate(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>()))
            .Returns(new InputTokenBound(
                InputTokenBoundStatus.Verified, 1024, strategy!, "SyntheticEvidence", null));
        var evaluator = new InputTokenBoundPolicyEvaluator(
            SyntheticRequestPolicy.Create(),
            calculator.Object,
            SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(CreateAuthorization(), Payload));
    }

    [Fact]
    public void INPUT_007_RejectsEmptyPayload()
    {
        var evaluator =
            SyntheticRequestPolicy
                .CreateInputBoundEvaluator();

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(),
                ReadOnlyMemory<byte>.Empty));
    }

    [Fact]
    public void INPUT_008_EnforcesNarrowerPolicy()
    {
        var evaluator =
            SyntheticRequestPolicy
                .CreateInputBoundEvaluator(
                    maximumInputTokens: 512,
                    syntheticInputTokens: 513);

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(),
                Payload));
    }

    [Fact]
    public void INPUT_009_RejectsUnauthorizedProvider()
    {
        var evaluator =
            SyntheticRequestPolicy
                .CreateInputBoundEvaluator();

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(provider: "Ollama"),
                Payload));
    }

    [Fact]
    public void INPUT_010_RejectsUnauthorizedModel()
    {
        var evaluator =
            SyntheticRequestPolicy
                .CreateInputBoundEvaluator();

        Assert.Throws<ProviderRequestRejectedException>(
            () => evaluator.Validate(
                CreateAuthorization(model: "Unknown"),
                Payload));
    }
}