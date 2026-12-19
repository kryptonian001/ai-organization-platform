using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Application.Interfaces.Security;

namespace Organization.Application.Interfaces.Financial;

public sealed record RequestCostBoundPolicyQuery(string Provider, string Model,
    string RequestedProcessingTier, string Currency);

public interface IRequestCostBoundPolicyResolver
{
    TrustedRequestCostBoundPolicy Resolve(RequestCostBoundPolicyQuery query);
}

public interface IBudgetReservationStore
{
    BudgetReservationResult TryReserve(BudgetReservationRequest request);
    bool RecordAuthorizationConsumption(BudgetReservationHandle owner,
        AuthorizationConsumptionEvidence evidence);
    DispatchAuthorizationResult AuthorizeFirstDispatch(BudgetReservationHandle owner);
    BudgetOperationResult ReleaseConfirmedNoDispatch(BudgetReservationHandle owner,
        string evidenceReference);
    BudgetOperationResult MarkUnresolved(Guid requestId, string reasonCode);
    BudgetSettlementResult Settle(BudgetSettlementEvidence evidence);
    BudgetReservationSnapshot? FindByRequestId(Guid requestId);
    BudgetAccountSnapshot GetSnapshot(string organizationId, string employeeId,
        BudgetPeriod period);
}

public interface IBudgetReservationService
{
    BudgetReservationResult Reserve(ProviderRequestAuthorization authorization,
        InputTokenBound inputBound, UsageExecutionContextSnapshot execution);
    bool BindAuthorizationToReservation(Guid requestId, BudgetReservationHandle owner);
    bool ConsumeAuthorization(Guid requestId, BudgetReservationHandle owner);
    DispatchAuthorizationResult AuthorizeFirstDispatch(BudgetReservationHandle owner);
    BudgetOperationResult ReleaseConfirmedNoDispatch(BudgetReservationHandle owner,
        string evidenceReference);
}

public interface ITrustedBudgetSettlementService
{
    BudgetSettlementResult SettleRecordedUsage(Guid requestId);
    BudgetOperationResult PreserveUnresolved(Guid requestId, string reasonCode);
}

public interface IBudgetProviderRequestAuthorizationContext
    : IProviderRequestAuthorizationContext
{
    bool TryBindReservation(Guid requestId, BudgetReservationHandle owner);
    bool TryConsume(Guid requestId, BudgetReservationHandle owner,
        out AuthorizationConsumptionEvidence? evidence);
    bool TryAuthorizeFirstDispatch(Guid requestId, BudgetReservationHandle owner,
        Func<DispatchAuthorizationResult> authorize,
        out DispatchAuthorizationResult? result);
}
