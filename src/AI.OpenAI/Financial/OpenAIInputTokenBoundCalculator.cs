using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace AI.OpenAI.Financial;

public sealed class OpenAIInputTokenBoundCalculator
    : IInputTokenBoundCalculator
{
    private readonly InputTokenEstimationPolicy _policy;

    public OpenAIInputTokenBoundCalculator(
        InputTokenEstimationPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        _policy = policy;
    }

    public InputTokenBound Calculate(
        string provider,
        string model,
        ReadOnlyMemory<byte> serializedRequest)
    {
        if (!string.Equals(
                provider,
                "OpenAI",
                StringComparison.Ordinal))
        {
            return Reject(
                InputTokenBoundStatus.Unsupported,
                "Unsupported provider.");
        }

        if (!string.Equals(
                model,
                "gpt-6-luna",
                StringComparison.Ordinal))
        {
            return Reject(
                InputTokenBoundStatus.Unsupported,
                "Unsupported model.");
        }

        if (serializedRequest.IsEmpty)
        {
            return Reject(
                InputTokenBoundStatus.Invalid,
                "Request payload is empty.");
        }

        try
        {
            var scaledBytes = checked(
                (long)serializedRequest.Length *
                _policy.SafetyPercentage);

            var estimate = checked(
                ((scaledBytes + 99L) / 100L) +
                _policy.FramingAllowanceTokens);

            return new InputTokenBound(
                Status: InputTokenBoundStatus.Estimated,
                MaximumInputTokens: null,
                Strategy:
                    "OpenAI.ChatCompletions.Utf8Bytes.v1",
                EvidenceReference:
                    "FIN-BOUND-002E-B:ADR-EST-001",
                RejectionReason: null,
                EstimatedInputTokens: estimate);
        }
        catch (OverflowException)
        {
            return Reject(
                InputTokenBoundStatus.Invalid,
                "Input-token estimate exceeds the supported range.");
        }
    }

    private static InputTokenBound Reject(
        InputTokenBoundStatus status,
        string reason)
    {
        return new InputTokenBound(
            status,
            MaximumInputTokens: null,
            Strategy: "OpenAI.ChatCompletions",
            EvidenceReference: null,
            RejectionReason: reason);
    }
}