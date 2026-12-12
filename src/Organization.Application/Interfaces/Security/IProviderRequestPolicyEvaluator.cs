using Organization.Contracts.Security;

namespace Organization.Application.Interfaces.Security;

public interface IProviderRequestPolicyEvaluator
{
    void Validate(
        ProviderRequestAuthorization authorization);
}
