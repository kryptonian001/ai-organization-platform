namespace Organization.Application.Interfaces.Security;

public interface IProviderResponseMetadataContext
{
    void SetProviderResponseMetadata(
        Guid requestId,
        string? providerRequestId,
        string? providerCompletionId);

    bool TryGetProviderResponseMetadata(
        Guid requestId,
        out string? providerRequestId,
        out string? providerCompletionId);
}
