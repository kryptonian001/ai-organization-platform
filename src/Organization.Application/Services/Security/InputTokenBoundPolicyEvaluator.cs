using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Security;

namespace Organization.Application.Services.Security;

public sealed class InputTokenBoundPolicyEvaluator
{
    private readonly ProviderRequestPolicy _policy;

    private readonly IInputTokenBoundCalculator _calculator;

    public InputTokenBoundPolicyEvaluator(
        ProviderRequestPolicy policy,
        IInputTokenBoundCalculator calculator)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(calculator);

        _policy = policy;
        _calculator = calculator;
    }

    public long Validate(
        ProviderRequestAuthorization authorization,
        ReadOnlyMemory<byte> serializedRequest)
    {
        ArgumentNullException.ThrowIfNull(authorization);

        if (!string.Equals(
                authorization.Provider,
                _policy.Provider,
                StringComparison.Ordinal))
        {
            throw new ProviderRequestRejectedException(
                "Provider exceeds trusted input-token policy.");
        }

        if (!string.Equals(
                authorization.Model,
                _policy.Model,
                StringComparison.Ordinal))
        {
            throw new ProviderRequestRejectedException(
                "Model exceeds trusted input-token policy.");
        }

        if (serializedRequest.IsEmpty)
        {
            throw new ProviderRequestRejectedException(
                "Input-token validation requires request content.");
        }

        var bound = _calculator.Calculate(
            authorization.Provider,
            authorization.Model,
            serializedRequest);

        if (bound is null || !bound.IsVerified)
        {
            throw new ProviderRequestRejectedException(
                "A verified input-token bound is unavailable.");
        }

        var maximumInputTokens =
            bound.MaximumInputTokens!.Value;

        if (maximumInputTokens >
            _policy.MaximumInputTokens)
        {
            throw new ProviderRequestRejectedException(
                "Input-token bound exceeds trusted request policy.");
        }

        return maximumInputTokens;
    }
}