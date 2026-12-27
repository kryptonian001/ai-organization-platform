using Organization.Application.Security;

namespace Organization.Application.Interfaces.Security;

public interface ICandidateValidationTerminal
{
    Task<CandidateValidationReport> ExecuteAsync(
        CandidateValidationPlan plan,
        CancellationToken cancellationToken);
}