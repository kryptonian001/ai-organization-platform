using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;

namespace AgentEvaluationTests.Infrastructure;

internal static class SyntheticRequestPolicy
{
    internal static ProviderRequestPolicy Create(
        int maximumOutputTokens = 2048,
        int lifetimeSeconds = 120,
        bool allowStreaming = true,
        bool allowNonStreaming = true,
        int maximumInputTokens = 16_384)
    {
        return new ProviderRequestPolicy(
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            maximumOutputTokens,
            TimeSpan.FromSeconds(lifetimeSeconds),
            allowStreaming,
            allowNonStreaming,
            maximumInputTokens);
    }

    internal static IProviderRequestPolicyEvaluator
        CreateEvaluator(
            TimeProvider? clock = null)
    {
        return new ProviderRequestPolicyEvaluator(
            Create(),
            clock ?? TimeProvider.System);
    }

    internal static InputTokenBoundPolicyEvaluator
    CreateInputBoundEvaluator(
        int maximumInputTokens = 16_384,
        long syntheticInputTokens = 1024,
        InputTokenEstimationPolicy? estimationPolicy = null)
    {
        return new InputTokenBoundPolicyEvaluator(
            Create(
                maximumInputTokens: maximumInputTokens),
            new SyntheticInputTokenBoundCalculator(
                syntheticInputTokens),
            estimationPolicy ?? CreateVerifiedOnlyEstimationPolicy());
    }

    internal static InputTokenEstimationPolicy
        CreateVerifiedOnlyEstimationPolicy() =>
        new(
            InputTokenAssessmentMode.VerifiedOnly,
            125,
            256);

    internal static InputTokenEstimationPolicy
        CreateAllowEstimatesPolicy() =>
        new(
            InputTokenAssessmentMode.AllowEstimates,
            125,
            256);
}