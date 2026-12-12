using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class SyntheticInputTokenBoundCalculator(
    long maximumInputTokens = 1024)
    : IInputTokenBoundCalculator
{
    public InputTokenBound Calculate(
        string provider,
        string model,
        ReadOnlyMemory<byte> serializedRequest)
    {
        return new InputTokenBound(
            InputTokenBoundStatus.Verified,
            maximumInputTokens,
            "Synthetic.TestOnly",
            "SYNTHETIC-TEST-EVIDENCE",
            RejectionReason: null);
    }
}