using Organization.Contracts.Models.Delegation;

namespace Organization.Application.Services.Delegation;

public interface IDelegationService
{
    Task<DelegationResult> ExecuteAsync(
        DelegationRequest request,
        CancellationToken cancellationToken = default);
}

