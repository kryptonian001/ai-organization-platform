namespace Organization.Contracts.Financial;

public enum UsageCostStatus
{
    Calculated = 1,
    Estimated = 2,
    MissingPricing = 3,
    IncompleteUsage = 4,
    InvalidUsage = 5,
    UnsupportedPricing = 6
}