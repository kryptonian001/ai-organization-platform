namespace Organization.Application.Security;

public enum ResourceReadOperation
{
    ReadWebsiteDiagnostics = 1,
    ReadRepositoryRevision,
    ReadWorkspaceRevision
}

public sealed record ResourceReadRequest(
    ResourceReadOperation Operation,
    string ResourceId,
    string? Revision = null);