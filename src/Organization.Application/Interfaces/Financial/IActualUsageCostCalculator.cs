using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Interfaces.Financial;

public interface IActualUsageCostCalculator
{
    UsageCostRecord Calculate(
        TokenUsageRecord usage,
        DateTimeOffset calculatedAt);
}
