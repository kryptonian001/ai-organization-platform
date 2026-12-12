using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace AI.OpenAI.Financial;

public sealed class OpenAIInputTokenBoundCalculator
    : IInputTokenBoundCalculator
{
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

        return Reject(
            InputTokenBoundStatus.Unverified,
            "A verified input-token bound is unavailable.");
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