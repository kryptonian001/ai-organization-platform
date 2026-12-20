using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;

namespace Organization.Application.Interfaces.Delegation;

public interface IDelegationService
{
    Task<DelegationResult> ExecuteAsync(
        DelegationRequest request,
        CancellationToken cancellationToken = default);

    Task<DelegationResult> ExecuteAsync(
    DelegationRequest request,
    AdvisoryExecutionOrigin origin,
    CancellationToken cancellationToken = default);
}

