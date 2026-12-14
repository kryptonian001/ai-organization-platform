namespace Organization.Contracts.Financial;

public enum UsageCostStatus
{
    Calculated = 1,
    Estimated = 2,
    MissingPricing = 3,
    IncompleteUsage = 4,
    InvalidUsage = 5,
    UnsupportedPricing = 6,
    Unknown = 7,
    KnownZero = 8,
    UnsupportedBillingEvidence = 9,
    UnauthorizedPricing = 10,
    AmbiguousPricing = 11,
    ArithmeticOverflow = 12
}