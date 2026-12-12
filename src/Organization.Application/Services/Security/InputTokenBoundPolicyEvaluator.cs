using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;

namespace Organization.Application.Services.Security;

public sealed class InputTokenBoundPolicyEvaluator
{
    private readonly ProviderRequestPolicy _policy;

    private readonly IInputTokenBoundCalculator _calculator;

    private readonly InputTokenEstimationPolicy
        _estimationPolicy;

    public InputTokenBoundPolicyEvaluator(
        ProviderRequestPolicy policy,
        IInputTokenBoundCalculator calculator,
        InputTokenEstimationPolicy estimationPolicy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(calculator);
        ArgumentNullException.ThrowIfNull(estimationPolicy);

        _policy = policy;
        _calculator = calculator;
        _estimationPolicy = estimationPolicy;
    }

    public InputTokenBound Evaluate(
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

        if (bound is null)
        {
            throw new ProviderRequestRejectedException(
                "A verified input-token bound is unavailable.");
        }

        long applicableTokens;

        if (bound.IsVerified)
        {
            applicableTokens = bound.MaximumInputTokens!.Value;
        }
        else if (bound.IsEstimated &&
                 _estimationPolicy.Mode ==
                     InputTokenAssessmentMode.AllowEstimates)
        {
            applicableTokens = bound.EstimatedInputTokens!.Value;
        }
        else
        {
            throw new ProviderRequestRejectedException(
                "A verified input-token bound is unavailable.");
        }

        if (applicableTokens >
            _policy.MaximumInputTokens)
        {
            throw new ProviderRequestRejectedException(
                "Input-token bound exceeds trusted request policy.");
        }

        return bound;
    }

    public long Validate(
        ProviderRequestAuthorization authorization,
        ReadOnlyMemory<byte> serializedRequest)
    {
        var bound = Evaluate(
            authorization,
            serializedRequest);

        if (!bound.IsVerified)
        {
            throw new ProviderRequestRejectedException(
                "A verified input-token bound is unavailable.");
        }

        return bound.MaximumInputTokens!.Value;
    }
}