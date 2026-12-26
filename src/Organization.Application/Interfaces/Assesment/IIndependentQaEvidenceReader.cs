using Organization.Domain.WorkItems;

namespace Organization.Application.Interfaces.Assessment;

public interface IIndependentQaEvidenceReader
{
    IndependentQaEvidence? GetVerifiedEvidence(
        Guid executionId,
        Guid qaAssignmentId);
}