using Moq;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace AgentEvaluationTests.Security;

internal static class SyntheticGateReservationService
{
    internal static Mock<IBudgetReservationService> Create(
        IBudgetProviderRequestAuthorizationContext? authorizationContext = null)
    {
        var service = new Mock<IBudgetReservationService>();
        var sync = new object();
        var reservations = new Dictionary<Guid, BudgetReservationHandle>();
        var dispatched = new HashSet<Guid>();

        service.Setup(x => x.Reserve(
                It.IsAny<Organization.Contracts.Security.ProviderRequestAuthorization>(),
                It.IsAny<Organization.Contracts.Financial.InputTokenBound>(),
                It.IsAny<UsageExecutionContextSnapshot>()))
            .Returns((Organization.Contracts.Security.ProviderRequestAuthorization authorization,
                InputTokenBound _, UsageExecutionContextSnapshot _) =>
            {
                lock (sync)
                {
                    if (reservations.TryGetValue(authorization.RequestId, out var existing))
                    {
                        return new BudgetReservationResult(
                            BudgetReservationDisposition.DuplicateRequest,
                            null,
                            existing.ReservationId,
                            "Request identity already has a synthetic reservation.");
                    }

                    var reservationId = Guid.NewGuid();
                    var owner = new BudgetReservationHandle(
                        reservationId,
                        Guid.NewGuid(),
                        authorization.RequestId);
                    reservations.Add(authorization.RequestId, owner);
                    return new BudgetReservationResult(
                        BudgetReservationDisposition.Created,
                        owner,
                        reservationId,
                        "Synthetic gate test reservation.");
                }
            });
        service.Setup(x => x.BindAuthorizationToReservation(
                It.IsAny<Guid>(), It.IsAny<BudgetReservationHandle>()))
            .Returns((Guid requestId, BudgetReservationHandle owner) =>
            {
                lock (sync)
                {
                    return requestId == owner.RequestId &&
                           reservations.TryGetValue(requestId, out var registered) &&
                           registered == owner &&
                           (authorizationContext is null ||
                            authorizationContext.TryBindReservation(requestId, owner));
                }
            });
        service.Setup(x => x.ConsumeAuthorization(
                It.IsAny<Guid>(), It.IsAny<BudgetReservationHandle>()))
            .Returns((Guid requestId, BudgetReservationHandle owner) =>
            {
                lock (sync)
                {
                    if (requestId != owner.RequestId ||
                        !reservations.TryGetValue(requestId, out var registered) ||
                        registered != owner)
                        return false;

                    return authorizationContext is null ||
                           authorizationContext.TryConsume(requestId, owner, out var evidence) && evidence is not null;
                }
            });
        service.Setup(x => x.AuthorizeFirstDispatch(It.IsAny<BudgetReservationHandle>()))
            .Returns((BudgetReservationHandle owner) =>
            {
                lock (sync)
                {
                    if (!reservations.TryGetValue(owner.RequestId, out var registered) ||
                        registered != owner || !dispatched.Add(owner.RequestId))
                    {
                        return Dispatch(owner, DispatchDisposition.AlreadyDispatched);
                    }
                }

                if (authorizationContext is not null)
                {
                    if (authorizationContext.TryAuthorizeFirstDispatch(
                        owner.RequestId,
                        owner,
                        () => Dispatch(owner, DispatchDisposition.AuthorizedFirstDispatch),
                        out var result) && result is not null)
                        return result;

                    return Dispatch(owner, DispatchDisposition.AuthorizationMismatch);
                }

                return Dispatch(owner, DispatchDisposition.AuthorizedFirstDispatch);
            });
        service.Setup(x => x.ReleaseConfirmedNoDispatch(
                It.IsAny<BudgetReservationHandle>(), It.IsAny<string>()))
            .Returns((BudgetReservationHandle owner, string _) => new BudgetOperationResult(
                BudgetOperationDisposition.Succeeded,
                owner.RequestId,
                owner.ReservationId,
                "Synthetic pre-dispatch release."));
        return service;
    }

    private static DispatchAuthorizationResult Dispatch(
        BudgetReservationHandle owner,
        DispatchDisposition disposition) =>
        new(disposition, owner.ReservationId, owner.RequestId, TimeProvider.System.GetUtcNow(), null);
}