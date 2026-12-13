using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Interfaces.Financial;

/// <summary>
/// Compatibility-only token-cost estimator retained for existing callers.
/// Actual usage cost must use <see cref="IActualUsageCostCalculator"/> so
/// recorded billing evidence and all approved pricing dimensions are required.
/// </summary>
public interface IUsageCostCalculator
{
    UsageCostRecord Calculate(
        TokenUsageRecord usage);
}
