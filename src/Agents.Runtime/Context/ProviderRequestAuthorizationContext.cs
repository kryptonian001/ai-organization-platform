using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;

namespace Agents.Runtime.Context;

public sealed class ProviderRequestAuthorizationContext
    : IBudgetProviderRequestAuthorizationContext,
      IProviderResponseMetadataContext
{
    private readonly AsyncLocal<AuthorizationState?> _current = new();
    private readonly TimeProvider _timeProvider;
    private readonly IProviderRequestPolicyEvaluator _policyEvaluator;

    public ProviderRequestAuthorizationContext(
        TimeProvider timeProvider,
        IProviderRequestPolicyEvaluator policyEvaluator)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(policyEvaluator);
        _timeProvider = timeProvider;
        _policyEvaluator = policyEvaluator;
    }

    public ProviderRequestAuthorization? Current
    {
        get
        {
            var state = _current.Value;
            if (state is null)
                return null;

            lock (state.Sync)
            {
                return state.Status == AuthorizationStatus.Available &&
                       state.Authorization.ExpiresAt > _timeProvider.GetUtcNow()
                    ? state.Authorization
                    : null;
            }
        }
    }

    public IDisposable BeginScope(ProviderRequestAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        var now = _timeProvider.GetUtcNow();
        if (authorization.RequestId == Guid.Empty ||
            string.IsNullOrWhiteSpace(authorization.AgentName) ||
            string.IsNullOrWhiteSpace(authorization.Provider) ||
            string.IsNullOrWhiteSpace(authorization.Model) ||
            string.IsNullOrWhiteSpace(authorization.ProcessingTier) ||
            authorization.MaximumOutputTokens <= 0 ||
            authorization.RequestOccurredAtUtc == default ||
            authorization.RequestOccurredAtUtc > authorization.IssuedAt ||
            authorization.IssuedAt > now ||
            authorization.ExpiresAt <= now ||
            authorization.ExpiresAt <= authorization.IssuedAt)
        {
            throw new ArgumentException("Invalid provider request authorization.", nameof(authorization));
        }

        _policyEvaluator.Validate(authorization);
        var previous = _current.Value;
        var state = new AuthorizationState(authorization);
        _current.Value = state;

        return new AuthorizationScope(() =>
        {
            lock (state.Sync)
            {
                state.Status = AuthorizationStatus.Revoked;
            }

            if (ReferenceEquals(_current.Value, state))
                _current.Value = previous;
        });
    }

    public bool TryConsume(Guid requestId) => false;

    public bool TryBindReservation(Guid requestId, BudgetReservationHandle owner)
    {
        var state = _current.Value;
        if (state is null || !IsValidOwner(requestId, owner))
            return false;

        lock (state.Sync)
        {
            if (state.Status != AuthorizationStatus.Available ||
                state.Authorization.RequestId != requestId ||
                state.Authorization.ExpiresAt <= _timeProvider.GetUtcNow() ||
                state.Owner is not null)
                return false;

            state.Owner = owner;
            return true;
        }
    }

    public bool TryConsume(
        Guid requestId,
        BudgetReservationHandle owner,
        out AuthorizationConsumptionEvidence? evidence)
    {
        evidence = null;
        var state = _current.Value;
        if (state is null || !IsValidOwner(requestId, owner))
            return false;

        lock (state.Sync)
        {
            var authorization = state.Authorization;
            var consumedAt = _timeProvider.GetUtcNow().ToUniversalTime();
            if (state.Status != AuthorizationStatus.Available ||
                authorization.RequestId != requestId ||
                !Equals(state.Owner, owner) ||
                authorization.ExpiresAt <= consumedAt ||
                authorization.RequestOccurredAtUtc == default ||
                authorization.RequestOccurredAtUtc > authorization.IssuedAt ||
                authorization.IssuedAt > consumedAt)
                return false;

            _policyEvaluator.Validate(authorization);
            var candidate = new AuthorizationConsumptionEvidence(
                authorization.RequestId,
                owner.ReservationId,
                authorization.AgentName,
                authorization.Provider,
                authorization.Model,
                authorization.ProcessingTier,
                authorization.IssuedAt.ToUniversalTime(),
                authorization.ExpiresAt.ToUniversalTime(),
                consumedAt);
            candidate.EnsureValid();

            state.Consumption = candidate;
            state.Status = AuthorizationStatus.Consumed;
            evidence = candidate;
            return true;
        }
    }

    public bool TryAuthorizeFirstDispatch(
        Guid requestId,
        BudgetReservationHandle owner,
        Func<DispatchAuthorizationResult> authorize,
        out DispatchAuthorizationResult? result)
    {
        ArgumentNullException.ThrowIfNull(authorize);
        result = null;
        var state = _current.Value;
        if (state is null || !IsValidOwner(requestId, owner))
            return false;

        lock (state.Sync)
        {
            var authorization = state.Authorization;
            if (state.Status != AuthorizationStatus.Consumed ||
                authorization.RequestId != requestId ||
                !Equals(state.Owner, owner) ||
                state.Consumption is null ||
                state.Consumption.ReservationId != owner.ReservationId ||
                authorization.ExpiresAt <= _timeProvider.GetUtcNow())
                return false;

            _policyEvaluator.Validate(authorization);
            var dispatch = authorize();
            if (dispatch.RequestId != requestId || dispatch.ReservationId != owner.ReservationId)
                return false;

            result = dispatch;
            return true;
        }
    }

    public void SetProviderResponseMetadata(
        Guid requestId,
        string? providerRequestId,
        string? providerCompletionId)
    {
        var state = _current.Value;
        if (state is null || state.Authorization.RequestId != requestId)
            return;

        lock (state.Sync)
        {
            if (state.Status != AuthorizationStatus.Revoked)
                state.ProviderMetadata = new ProviderResponseMetadataSnapshot(
                    providerRequestId,
                    providerCompletionId);
        }
    }

    public bool TryGetProviderResponseMetadata(
        Guid requestId,
        out string? providerRequestId,
        out string? providerCompletionId)
    {
        var state = _current.Value;
        if (state is null || state.Authorization.RequestId != requestId)
        {
            providerRequestId = null;
            providerCompletionId = null;
            return false;
        }

        lock (state.Sync)
        {
            providerRequestId = state.ProviderMetadata?.ProviderRequestId;
            providerCompletionId = state.ProviderMetadata?.ProviderCompletionId;
            return state.ProviderMetadata is not null &&
                   state.Status != AuthorizationStatus.Revoked;
        }
    }

    private static bool IsValidOwner(Guid requestId, BudgetReservationHandle? owner)
    {
        if (requestId == Guid.Empty || owner is null || owner.RequestId != requestId)
            return false;

        try
        {
            owner.EnsureValid();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private enum AuthorizationStatus
    {
        Available,
        Consumed,
        Revoked
    }

    private sealed class AuthorizationState(ProviderRequestAuthorization authorization)
    {
        public object Sync { get; } = new();
        public ProviderRequestAuthorization Authorization { get; } = authorization;
        public AuthorizationStatus Status { get; set; }
        public BudgetReservationHandle? Owner { get; set; }
        public AuthorizationConsumptionEvidence? Consumption { get; set; }
        public ProviderResponseMetadataSnapshot? ProviderMetadata { get; set; }
    }

    private sealed record ProviderResponseMetadataSnapshot(
        string? ProviderRequestId,
        string? ProviderCompletionId);

    private sealed class AuthorizationScope(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}