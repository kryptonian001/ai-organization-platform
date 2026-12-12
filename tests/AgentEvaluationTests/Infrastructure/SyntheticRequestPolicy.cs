using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Security;

namespace AgentEvaluationTests.Infrastructure;

internal static class SyntheticRequestPolicy
{
    internal static ProviderRequestPolicy Create(
        int maximumOutputTokens = 2048,
        int lifetimeSeconds = 120,
        bool allowStreaming = true,
        bool allowNonStreaming = true)
    {
        return new ProviderRequestPolicy(
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            maximumOutputTokens,
            TimeSpan.FromSeconds(lifetimeSeconds),
            allowStreaming,
            allowNonStreaming);
    }

    internal static IProviderRequestPolicyEvaluator
        CreateEvaluator(
            TimeProvider? clock = null)
    {
        return new ProviderRequestPolicyEvaluator(
            Create(),
            clock ?? TimeProvider.System);
    }
}