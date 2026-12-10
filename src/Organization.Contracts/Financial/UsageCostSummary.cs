namespace Organization.Contracts.Financial;

public sealed record UsageCostSummary(
    Guid ExecutionId,
    int RequestCount,
    int CalculatedRequestCount,
    int EstimatedRequestCount,
    int UnknownCostRequestCount,
    decimal? CalculatedSubtotal,
    decimal? EstimatedSubtotal,
    decimal? ReportedCostSubtotal,
    bool AllRequestsPriced,
    bool AllRequestsCalculated,
    string? Currency,
    IReadOnlyList<UsageCostRecord> Costs);