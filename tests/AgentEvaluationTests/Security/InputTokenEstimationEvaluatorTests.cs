using AgentEvaluationTests.Infrastructure;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class InputTokenEstimationEvaluatorTests
{
    private static readonly byte[] Payload = "{\"model\":\"gpt-6-luna\"}"u8.ToArray();

    private static ProviderRequestAuthorization Authorization()
    {
        var now = DateTimeOffset.UtcNow;
        return new ProviderRequestAuthorization(
            Guid.NewGuid(), Guid.NewGuid(), null, "CTO", "OpenAI", "gpt-6-luna", "Standard", 2048, false,
            now, now.AddMinutes(1), now);
    }

    [Fact]
    public void VerifiedOnlyAcceptsVerified()
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy(), Verified(1024));
        Assert.Equal(1024, evaluator.Validate(Authorization(), Payload));
    }

    [Fact]
    public void VerifiedOnlyRejectsEstimated()
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy(), Estimated(1024));
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void AllowEstimatesAcceptsVerified()
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Verified(1024));
        var result = evaluator.Evaluate(Authorization(), Payload);
        Assert.True(result.IsVerified);
    }

    [Fact]
    public void AllowEstimatesAcceptsEstimated()
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Estimated(1024));
        var result = evaluator.Evaluate(Authorization(), Payload);
        Assert.True(result.IsEstimated);
        Assert.Equal(1024, result.EstimatedInputTokens);
    }

    [Fact]
    public void EstimateExactlyAtDefaultCeilingIsAccepted()
    {
        var result = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Estimated(16384), maximum: 16384)
            .Evaluate(Authorization(), Payload);
        Assert.True(result.IsEstimated);
        Assert.Equal(16384, result.EstimatedInputTokens);
    }

    [Theory]
    [InlineData(16383, 16384)]
    [InlineData(512, 512)]
    public void EstimateBelowCeilingIsAccepted(long estimate, int ceiling)
    {
        var result = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Estimated(estimate), maximum: ceiling)
            .Evaluate(Authorization(), Payload);
        Assert.True(result.IsEstimated);
        Assert.Equal(estimate, result.EstimatedInputTokens);
    }

    [Theory]
    [InlineData(16385, 16384)]
    [InlineData(513, 512)]
    public void EstimateAboveCeilingIsRejected(long estimate, int ceiling)
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Estimated(estimate), maximum: ceiling);
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void ExactCeilingIsAccepted()
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy(), Verified(16384), maximum: 16384);
        Assert.Equal(16384, evaluator.Evaluate(Authorization(), Payload).MaximumInputTokens);
    }

    [Theory]
    [InlineData(16385)]
    [InlineData(32768)]
    public void AboveCeilingIsRejected(long count)
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Estimated(count));
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void NarrowerCeilingIsEnforced()
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Estimated(513), maximum: 512);
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void NullAssessmentIsRejected()
    {
        var calculator = new Mock<IInputTokenBoundCalculator>();
        calculator.Setup(x => x.Calculate(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>()))
            .Returns((InputTokenBound)null!);
        var evaluator = new InputTokenBoundPolicyEvaluator(SyntheticRequestPolicy.Create(), calculator.Object,
            SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Evaluate(Authorization(), Payload));
    }

    [Theory]
    [InlineData(InputTokenBoundStatus.Unverified)]
    [InlineData(InputTokenBoundStatus.Unsupported)]
    [InlineData(InputTokenBoundStatus.Invalid)]
    [InlineData((InputTokenBoundStatus)99)]
    public void OtherAndUndefinedStatusAreRejected(InputTokenBoundStatus status)
    {
        var bound = new InputTokenBound(status, 1024, "Strategy", "Evidence", null);
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound);
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Evaluate(Authorization(), Payload));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void InvalidEstimatedCountsAreRejected(long count)
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", "Evidence", null, count);
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound);
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void LegacyValidateRejectsEstimateEvenInAllowMode()
    {
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), Estimated(1024));
        Assert.Throws<ProviderRequestRejectedException>(() => evaluator.Validate(Authorization(), Payload));
    }

    [Fact]
    public void CalculatorIsCalledExactlyOnce()
    {
        var calculator = new Mock<IInputTokenBoundCalculator>();
        var bound = Verified(1024);
        calculator.Setup(x => x.Calculate("OpenAI", "gpt-6-luna", It.IsAny<ReadOnlyMemory<byte>>())).Returns(bound);
        var evaluator = new InputTokenBoundPolicyEvaluator(SyntheticRequestPolicy.Create(), calculator.Object,
            SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());
        evaluator.Evaluate(Authorization(), Payload);
        calculator.Verify(x => x.Calculate("OpenAI", "gpt-6-luna", It.IsAny<ReadOnlyMemory<byte>>()), Times.Once);
    }

    [Fact]
    public void OriginalAcceptedAssessmentIsPreserved()
    {
        var bound = Estimated(1024);
        var evaluator = Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound);
        Assert.Same(bound, evaluator.Evaluate(Authorization(), Payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void MalformedEstimateStrategyIsRejected(string? strategy)
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Estimated, null, strategy!, "Evidence", null, 1024);
        Assert.Throws<ProviderRequestRejectedException>(() =>
            Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound).Evaluate(Authorization(), Payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void MalformedEstimateEvidenceIsRejected(string? evidence)
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", evidence, null, 1024);
        Assert.Throws<ProviderRequestRejectedException>(() =>
            Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound).Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void RejectionReasonIsRejected()
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Estimated, null, "Strategy", "Evidence", "Rejected", 1024);
        Assert.Throws<ProviderRequestRejectedException>(() =>
            Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound).Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void EstimatedWithMaximumIsRejected()
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Estimated, 1024, "Strategy", "Evidence", null, 1024);
        Assert.Throws<ProviderRequestRejectedException>(() =>
            Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound).Evaluate(Authorization(), Payload));
    }

    [Fact]
    public void VerifiedWithEstimateIsRejected()
    {
        var bound = new InputTokenBound(InputTokenBoundStatus.Verified, 1024, "Strategy", "Evidence", null, 1024);
        Assert.Throws<ProviderRequestRejectedException>(() =>
            Create(SyntheticRequestPolicy.CreateAllowEstimatesPolicy(), bound).Evaluate(Authorization(), Payload));
    }

    private static InputTokenBound Verified(long count) =>
        new(InputTokenBoundStatus.Verified, count, "Synthetic", "Evidence", null);

    private static InputTokenBound Estimated(long count) =>
        new(InputTokenBoundStatus.Estimated, null, "OpenAI.ChatCompletions.Utf8Bytes.v1", "FIN-BOUND-002E-B:ADR-EST-001", null, count);

    private static InputTokenBoundPolicyEvaluator Create(
        InputTokenEstimationPolicy estimationPolicy,
        InputTokenBound bound,
        int maximum = 16384)
    {
        var calculator = new Mock<IInputTokenBoundCalculator>();
        calculator.Setup(x => x.Calculate(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>())).Returns(bound);
        return new InputTokenBoundPolicyEvaluator(
            SyntheticRequestPolicy.Create(maximumInputTokens: maximum),
            calculator.Object,
            estimationPolicy);
    }
}
