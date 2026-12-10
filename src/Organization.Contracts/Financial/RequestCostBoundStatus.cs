namespace Organization.Contracts.Financial;

public enum RequestCostBoundStatus
{
    Bounded = 1,
    InvalidRequest = 2,
    MissingPolicy = 3,
    UnsupportedRequest = 4,
    UnverifiedLimits = 5,
    IncompleteBillingCoverage = 6,
    ArithmeticOverflow = 7
}