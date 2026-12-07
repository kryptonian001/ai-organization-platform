using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Interfaces.Financial;

public interface IUsageCostCalculator
{
    UsageCostRecord Calculate(
        TokenUsageRecord usage);
}