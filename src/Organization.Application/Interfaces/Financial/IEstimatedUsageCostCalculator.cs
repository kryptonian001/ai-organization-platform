using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Interfaces.Financial;

public interface IEstimatedUsageCostCalculator
{
    UsageCostRecord Calculate(
        TokenUsageRecord usage,
        DateTimeOffset calculatedAt);
}
