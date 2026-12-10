namespace Organization.Contracts.Financial;

public sealed record RequestCostBoundResult(
    Guid RequestId,
    Guid? PolicyId,
    RequestCostBoundStatus Status,
    string? Currency,
    decimal? MaximumInputCost,
    decimal? MaximumOutputCost,
    decimal? MaximumAdditionalCost,
    decimal? MaximumTotalCost,
    string? Reason)
{
    public bool IsBounded =>
        Status == RequestCostBoundStatus.Bounded &&
        MaximumTotalCost.HasValue;
}