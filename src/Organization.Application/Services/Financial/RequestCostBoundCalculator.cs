using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Application.Services.Financial;

public sealed class RequestCostBoundCalculator
    : IRequestCostBoundCalculator
{
    private const long AbsoluteMaximumTokens =
        1_000_000_000;

    private const int AbsoluteMaximumAttempts = 100;

    private const decimal AbsoluteMaximumRate =
        1_000_000m;

    private const decimal RateScale =
        1_000_000m;

    private const decimal CostScale =
        1_000_000_000_000m;

    public RequestCostBoundResult Calculate(
        RequestCostBoundInput input,
        RequestCostBoundPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!IsValidRequestIdentity(input))
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.InvalidRequest,
                "Request identity is invalid.");
        }

        if (policy is null)
        {
            return Reject(
                input,
                null,
                RequestCostBoundStatus.MissingPolicy,
                "No request cost bound policy was supplied.");
        }

        if (!IsValidPolicy(policy))
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.UnsupportedRequest,
                "The supplied policy is invalid or unsupported.");
        }

        if (!MatchesPolicy(input, policy))
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.UnsupportedRequest,
                "The request does not match the policy.");
        }

        if (input.RequestedAt < policy.EffectiveFrom ||
            input.RequestedAt >= policy.ExpiresAt)
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.UnsupportedRequest,
                "The policy is not effective at the request time.");
        }

        if (!policy.BillingCoverageVerified)
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.IncompleteBillingCoverage,
                "The policy does not cover all applicable charges.");
        }

        if (input.MaximumInputTokens is < 0 ||
            input.MaximumOutputTokens is <= 0 ||
            input.MaximumAttempts is <= 0)
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.InvalidRequest,
                "One or more request limits are invalid.");
        }

        if (input.MaximumInputTokens is not long inputTokens ||
            input.MaximumOutputTokens is not long outputTokens ||
            input.MaximumAttempts is not int attempts ||
            !input.InputLimitVerified ||
            !input.OutputLimitVerified ||
            !input.AttemptLimitVerified)
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.UnverifiedLimits,
                "One or more request limits are unknown or unverified.");
        }

        if (inputTokens > policy.MaximumSupportedInputTokens ||
            outputTokens > policy.MaximumSupportedOutputTokens ||
            attempts > policy.MaximumSupportedAttempts)
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.UnsupportedRequest,
                "The request exceeds supported policy limits.");
        }

        try
        {
            checked
            {
                decimal inputCostUnits =
                    inputTokens *
                    (policy.MaximumInputPricePerMillionTokens *
                     RateScale) *
                    attempts;

                decimal outputCostUnits =
                    outputTokens *
                    (policy.MaximumOutputPricePerMillionTokens *
                     RateScale) *
                    attempts;

                decimal additionalCostUnits =
                    policy.MaximumAdditionalCostPerAttempt *
                    CostScale *
                    attempts;

                decimal totalCostUnits =
                    inputCostUnits +
                    outputCostUnits +
                    additionalCostUnits;

                return new RequestCostBoundResult(
                    RequestId: input.RequestId,
                    PolicyId: policy.PolicyId,
                    Status: RequestCostBoundStatus.Bounded,
                    Currency: policy.Currency,
                    MaximumInputCost:
                        inputCostUnits / CostScale,
                    MaximumOutputCost:
                        outputCostUnits / CostScale,
                    MaximumAdditionalCost:
                        additionalCostUnits / CostScale,
                    MaximumTotalCost:
                        totalCostUnits / CostScale,
                    Reason: null);
            }
        }
        catch (OverflowException)
        {
            return Reject(
                input,
                policy,
                RequestCostBoundStatus.ArithmeticOverflow,
                "The request cost cannot be represented safely.");
        }
    }

    private static bool IsValidRequestIdentity(
        RequestCostBoundInput input)
    {
        return input.RequestId != Guid.Empty &&
               !string.IsNullOrWhiteSpace(input.Provider) &&
               !string.IsNullOrWhiteSpace(input.Model) &&
               !string.IsNullOrWhiteSpace(
                   input.RequestedProcessingTier) &&
               input.RequestedAt != default;
    }

    private static bool IsValidPolicy(
        RequestCostBoundPolicy policy)
    {
        return policy.PolicyId != Guid.Empty &&

               !string.IsNullOrWhiteSpace(policy.Provider) &&

               !string.IsNullOrWhiteSpace(policy.Model) &&

               !string.IsNullOrWhiteSpace(
                   policy.RequestedProcessingTier) &&

               string.Equals(
                   policy.Currency,
                   "USD",
                   StringComparison.Ordinal) &&

               policy.MaximumSupportedInputTokens > 0 &&

               policy.MaximumSupportedInputTokens
                   <= AbsoluteMaximumTokens &&

               policy.MaximumSupportedOutputTokens > 0 &&

               policy.MaximumSupportedOutputTokens
                   <= AbsoluteMaximumTokens &&

               policy.MaximumSupportedAttempts > 0 &&

               policy.MaximumSupportedAttempts
                   <= AbsoluteMaximumAttempts &&

               IsSupportedRate(
                   policy.MaximumInputPricePerMillionTokens) &&

               IsSupportedRate(
                   policy.MaximumOutputPricePerMillionTokens) &&

               IsSupportedRate(
                   policy.MaximumAdditionalCostPerAttempt) &&

               policy.EffectiveFrom != default &&

               policy.ExpiresAt > policy.EffectiveFrom &&

               !string.IsNullOrWhiteSpace(
                   policy.ApprovalReference);
    }

    private static bool IsSupportedRate(decimal value)
    {
        return value >= 0m &&
               value <= AbsoluteMaximumRate &&
               decimal.Round(value, 6) == value;
    }

    private static bool MatchesPolicy(
        RequestCostBoundInput input,
        RequestCostBoundPolicy policy)
    {
        return string.Equals(
                   input.Provider,
                   policy.Provider,
                   StringComparison.OrdinalIgnoreCase) &&

               string.Equals(
                   input.Model,
                   policy.Model,
                   StringComparison.Ordinal) &&

               string.Equals(
                   input.RequestedProcessingTier,
                   policy.RequestedProcessingTier,
                   StringComparison.Ordinal);
    }

    private static RequestCostBoundResult Reject(
        RequestCostBoundInput input,
        RequestCostBoundPolicy? policy,
        RequestCostBoundStatus status,
        string reason)
    {
        return new RequestCostBoundResult(
            RequestId: input.RequestId,
            PolicyId: policy?.PolicyId,
            Status: status,
            Currency: null,
            MaximumInputCost: null,
            MaximumOutputCost: null,
            MaximumAdditionalCost: null,
            MaximumTotalCost: null,
            Reason: reason);
    }
}