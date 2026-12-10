using Organization.Contracts.Usage;

namespace Organization.Application.Interfaces.Usage;

public interface IUsageRecorder
{
    void Record(TokenUsageRecord record);

    IReadOnlyList<TokenUsageRecord> GetRecords();

    IReadOnlyList<TokenUsageRecord> GetRecords(
        Guid executionId);
}