using Organization.Application.Interfaces.Security;
using Organization.Contracts.Security;

namespace Agents.Runtime.Context;

public sealed class ProviderRequestAuthorizationContext
    : IProviderRequestAuthorizationContext,
      IProviderResponseMetadataContext
{
    private readonly AsyncLocal<AuthorizationState?> _current
        = new();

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

            if (state is null ||
                Volatile.Read(ref state.Status) != 0 ||
                state.Authorization.ExpiresAt <=
                    _timeProvider.GetUtcNow())
            {
                return null;
            }

            return state.Authorization;
        }
    }

    public IDisposable BeginScope(
        ProviderRequestAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);

        if (authorization.RequestId == Guid.Empty ||
            string.IsNullOrWhiteSpace(authorization.AgentName) ||
            string.IsNullOrWhiteSpace(authorization.Provider) ||
            string.IsNullOrWhiteSpace(authorization.Model) ||
            string.IsNullOrWhiteSpace(authorization.ProcessingTier) ||
            authorization.MaximumOutputTokens <= 0 ||
            authorization.IssuedAt > _timeProvider.GetUtcNow() ||
            authorization.ExpiresAt <= _timeProvider.GetUtcNow() ||
            authorization.ExpiresAt <= authorization.IssuedAt)
        {
            throw new ArgumentException(
                "Invalid provider request authorization.",
                nameof(authorization));
        }

        var previous = _current.Value;

        _policyEvaluator.Validate(authorization);

        var state = new AuthorizationState(authorization);

        _current.Value = state;

        return new AuthorizationScope(() =>
        {
            Interlocked.Exchange(ref state.Status, 2);

            if (ReferenceEquals(_current.Value, state))
            {
                _current.Value = previous;
            }
        });
    }

    public bool TryConsume(Guid requestId)
    {
        var state = _current.Value;

        if (state is null ||
            state.Authorization.RequestId != requestId)
        {
            return false;
        }

        if (Interlocked.CompareExchange(
            ref state.Status,
            1,
            0) != 0)
        {
            return false;
        }

        if (state.Authorization.ExpiresAt >
            _timeProvider.GetUtcNow())
        {
            return true;
        }

        Interlocked.CompareExchange(
            ref state.Status,
            2,
            1);
        return false;
    }

    public void SetProviderResponseMetadata(
        Guid requestId,
        string? providerRequestId,
        string? providerCompletionId)
    {
        var state = _current.Value;

        if (state is null ||
            state.Authorization.RequestId != requestId)
        {
            return;
        }

        state.SetProviderResponseMetadata(
            providerRequestId,
            providerCompletionId);
    }

    public bool TryGetProviderResponseMetadata(
        Guid requestId,
        out string? providerRequestId,
        out string? providerCompletionId)
    {
        var state = _current.Value;

        if (state is null ||
            state.Authorization.RequestId != requestId)
        {
            providerRequestId = null;
            providerCompletionId = null;
            return false;
        }

        return state.TryGetProviderResponseMetadata(
            out providerRequestId,
            out providerCompletionId);
    }

    private sealed class AuthorizationState(
        ProviderRequestAuthorization authorization)
    {
        private volatile ProviderResponseMetadataSnapshot? _providerMetadata;

        public ProviderRequestAuthorization Authorization { get; }
            = authorization;

        // 0 = Available
        // 1 = Consumed
        // 2 = Revoked
        public int Status;

        public void SetProviderResponseMetadata(
            string? providerRequestId,
            string? providerCompletionId)
        {
            _providerMetadata = new ProviderResponseMetadataSnapshot(
                providerRequestId,
                providerCompletionId);
        }

        public bool TryGetProviderResponseMetadata(
            out string? providerRequestId,
            out string? providerCompletionId)
        {
            var snapshot = _providerMetadata;

            providerRequestId = snapshot?.ProviderRequestId;
            providerCompletionId = snapshot?.ProviderCompletionId;
            return snapshot is not null;
        }
    }

    private sealed record ProviderResponseMetadataSnapshot(
        string? ProviderRequestId,
        string? ProviderCompletionId);

    private sealed class AuthorizationScope(Action dispose)
        : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose()
        {
            Interlocked.Exchange(ref _dispose, null)?.Invoke();
        }
    }
}