using AgentEvaluationTests.Infrastructure;
using Organization.Application.Exceptions;
using Organization.Application.Services.Security;
using Organization.Contracts.Security;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class ProviderRequestPolicyTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ProviderRequestAuthorization Authorization()
    {
        return new ProviderRequestAuthorization(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            2048,
            false,
            Now,
            Now.AddMinutes(2),
            Now);
    }

    private static ProviderRequestPolicyEvaluator Evaluator(
        ProviderRequestPolicy? policy = null)
    {
        return new ProviderRequestPolicyEvaluator(
            policy ?? SyntheticRequestPolicy.Create(),
            new FixedTimeProvider(Now));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1024)]
    [InlineData(2048)]
    public void POLICY_001_ApprovedOutputLimitsAreAccepted(
        int maximumOutputTokens)
    {
        var authorization = Authorization() with
        {
            MaximumOutputTokens = maximumOutputTokens
        };

        Evaluator().Validate(authorization);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(2049)]
    [InlineData(int.MaxValue)]
    public void POLICY_002_InvalidOutputLimitsAreRejected(
        int maximumOutputTokens)
    {
        var authorization = Authorization() with
        {
            MaximumOutputTokens = maximumOutputTokens
        };

        var exception =
            Assert.Throws<ProviderRequestRejectedException>(
                () => Evaluator().Validate(authorization));

        Assert.Equal(
            "Output-token limit exceeds trusted request policy.",
            exception.Reason);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("Ollama")]
    [InlineData("openai")]
    [InlineData("")]
    public void POLICY_003_UnauthorizedProvidersAreRejected(
        string provider)
    {
        var authorization = Authorization() with
        {
            Provider = provider
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Theory]
    [InlineData("unknown-model")]
    [InlineData("GPT-6-LUNA")]
    [InlineData("")]
    public void POLICY_004_UnauthorizedModelsAreRejected(
        string model)
    {
        var authorization = Authorization() with
        {
            Model = model
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Theory]
    [InlineData("Fast")]
    [InlineData("Priority")]
    [InlineData("standard")]
    [InlineData("")]
    public void POLICY_005_UnauthorizedTiersAreRejected(
        string processingTier)
    {
        var authorization = Authorization() with
        {
            ProcessingTier = processingTier
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    [InlineData(120)]
    public void POLICY_006_ApprovedLifetimesAreAccepted(
        int seconds)
    {
        var authorization = Authorization() with
        {
            ExpiresAt = Now.AddSeconds(seconds)
        };

        Evaluator().Validate(authorization);
    }

    [Theory]
    [InlineData(121)]
    [InlineData(600)]
    [InlineData(86400)]
    public void POLICY_007_ExcessiveLifetimesAreRejected(
        int seconds)
    {
        var authorization = Authorization() with
        {
            ExpiresAt = Now.AddSeconds(seconds)
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Fact]
    public void POLICY_008_OneTickBeyondLifetimeIsRejected()
    {
        var authorization = Authorization() with
        {
            ExpiresAt = Now.AddMinutes(2).AddTicks(1)
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Fact]
    public void POLICY_009_ExpiredAuthorizationIsRejected()
    {
        var authorization = Authorization() with
        {
            IssuedAt = Now.AddMinutes(-2),
            ExpiresAt = Now
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Fact]
    public void POLICY_010_FutureIssuanceIsRejected()
    {
        var authorization = Authorization() with
        {
            IssuedAt = Now.AddSeconds(1)
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void POLICY_011_ApprovedExecutionModesAreAccepted(
        bool streaming)
    {
        var authorization = Authorization() with
        {
            IsStreaming = streaming
        };

        Evaluator().Validate(authorization);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void POLICY_012_DisabledExecutionModesAreRejected(
        bool streaming)
    {
        var policy = SyntheticRequestPolicy.Create(
            allowStreaming: !streaming,
            allowNonStreaming: streaming);

        var authorization = Authorization() with
        {
            IsStreaming = streaming
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator(policy).Validate(authorization));
    }

    [Fact]
    public void POLICY_013_NarrowerConfiguredLimitIsEnforced()
    {
        var policy = SyntheticRequestPolicy.Create(
            maximumOutputTokens: 512);

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator(policy).Validate(Authorization()));

        Evaluator(policy).Validate(
            Authorization() with
            {
                MaximumOutputTokens = 512
            });
    }

    [Fact]
    public void POLICY_014_EmptyRequestIdentifierIsRejected()
    {
        var authorization = Authorization() with
        {
            RequestId = Guid.Empty
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    [Fact]
    public void POLICY_015_MissingAgentIdentityIsRejected()
    {
        var authorization = Authorization() with
        {
            AgentName = ""
        };

        Assert.Throws<ProviderRequestRejectedException>(
            () => Evaluator().Validate(authorization));
    }

    private sealed class FixedTimeProvider(
        DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}