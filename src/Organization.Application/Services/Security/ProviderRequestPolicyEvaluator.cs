using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Security;
using Organization.Contracts.Security;

namespace Organization.Application.Services.Security;

public sealed class ProviderRequestPolicyEvaluator
    : IProviderRequestPolicyEvaluator
{
    private readonly ProviderRequestPolicy _policy;
    private readonly TimeProvider _timeProvider;

    public ProviderRequestPolicyEvaluator(
        ProviderRequestPolicy policy,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _policy = policy;
        _timeProvider = timeProvider;
    }

    public void Validate(
        ProviderRequestAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);

        var now = _timeProvider.GetUtcNow();

        Require(
            authorization.RequestId != Guid.Empty,
            "Invalid request identifier.");

        Require(
            !string.IsNullOrWhiteSpace(
                authorization.AgentName),
            "Invalid agent identity.");

        Require(
            string.Equals(
                authorization.Provider,
                _policy.Provider,
                StringComparison.Ordinal),
            "Provider exceeds trusted request policy.");

        Require(
            string.Equals(
                authorization.Model,
                _policy.Model,
                StringComparison.Ordinal),
            "Model exceeds trusted request policy.");

        Require(
            string.Equals(
                authorization.ProcessingTier,
                _policy.ProcessingTier,
                StringComparison.Ordinal),
            "Processing tier exceeds trusted request policy.");

        Require(
            authorization.MaximumOutputTokens > 0 &&
            authorization.MaximumOutputTokens <=
                _policy.MaximumOutputTokens,
            "Output-token limit exceeds trusted request policy.");

        Require(
            authorization.IssuedAt <= now &&
            authorization.RequestOccurredAtUtc != default &&
            authorization.RequestOccurredAtUtc <= authorization.IssuedAt,
            "Authorization issuance or request-occurrence time is invalid.");

        Require(
            authorization.ExpiresAt > now,
            "Authorization has expired.");

        Require(
            authorization.ExpiresAt >
                authorization.IssuedAt,
            "Authorization lifetime is invalid.");

        Require(
            authorization.ExpiresAt -
                authorization.IssuedAt <=
                    _policy.MaximumAuthorizationLifetime,
            "Authorization lifetime exceeds trusted request policy.");

        Require(
            authorization.IsStreaming
                ? _policy.AllowStreaming
                : _policy.AllowNonStreaming,
            "Execution mode exceeds trusted request policy.");
    }

    private static void Require(
        bool condition,
        string reason)
    {
        if (!condition)
        {
            throw new ProviderRequestRejectedException(reason);
        }
    }
}