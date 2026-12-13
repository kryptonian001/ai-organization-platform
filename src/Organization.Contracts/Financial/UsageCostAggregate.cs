namespace Organization.Contracts.Financial;

public sealed record UsageCostAggregate(
    int TotalUniqueRequestCount,
    int CalculatedRequestCount,
    int KnownZeroRequestCount,
    int UnknownRequestCount,
    int InvalidRequestCount,
    int UnsupportedRequestCount,
    int UnauthorizedRequestCount,
    int EstimatedRequestCount,
    bool CompleteFinancialExposureKnown,
    IReadOnlyList<UsageCostCurrencyAggregate> CurrencyTotals,
    IReadOnlyList<UsageCostRecord> Records);

public sealed record UsageCostCurrencyAggregate(
    string? Currency,
    int CalculatedRequestCount,
    int KnownZeroRequestCount,
    int UnknownRequestCount,
    int InvalidRequestCount,
    int UnsupportedRequestCount,
    int UnauthorizedRequestCount,
    int EstimatedRequestCount,
    decimal? CalculatedSubtotal,
    decimal? EstimatedSubtotal,
    bool CompleteFinancialExposureKnown);
