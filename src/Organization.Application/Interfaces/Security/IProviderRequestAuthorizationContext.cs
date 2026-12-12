using Organization.Contracts.Security;

namespace Organization.Application.Interfaces.Security;

public interface IProviderRequestAuthorizationContext
{
    ProviderRequestAuthorization? Current { get; }

    IDisposable BeginScope(
        ProviderRequestAuthorization authorization);

    bool TryConsume(Guid requestId);
}