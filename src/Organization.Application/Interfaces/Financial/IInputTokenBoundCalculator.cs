using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Financial;

public interface IInputTokenBoundCalculator
{
    InputTokenBound Calculate(
        string provider,
        string model,
        ReadOnlyMemory<byte> serializedRequest);
}