namespace Organization.Domain.Resources;

public sealed record PilotResourceScope
{
    public string OrganizationId { get; }
    public string WebsiteId { get; }
    public string RepositoryId { get; }
    public string RepositoryRevision { get; }
    public string EngineerWorkspaceId { get; }
    public string QaWorkspaceId { get; }

    public PilotResourceScope(
        string organizationId,
        string websiteId,
        string repositoryId,
        string repositoryRevision,
        string engineerWorkspaceId,
        string qaWorkspaceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(
            organizationId);

        OrganizationId = organizationId;

        WebsiteId = ValidateIdentifier(websiteId);
        RepositoryId = ValidateIdentifier(repositoryId);

        EngineerWorkspaceId =
            ValidateIdentifier(engineerWorkspaceId);

        QaWorkspaceId =
            ValidateIdentifier(qaWorkspaceId);

        if (StringComparer.Ordinal.Equals(
                EngineerWorkspaceId,
                QaWorkspaceId))
        {
            throw new ArgumentException(
                "Engineering and QA workspaces must be separate.");
        }

        if (repositoryRevision is null ||
            repositoryRevision.Length is not (40 or 64) ||
            !repositoryRevision.All(c =>
                c is >= '0' and <= '9' or
                     >= 'a' and <= 'f'))
        {
            throw new ArgumentException(
                "A canonical repository commit SHA is required.",
                nameof(repositoryRevision));
        }

        RepositoryRevision = repositoryRevision;
    }

    private static string ValidateIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value.Length > 64 ||
            !value.All(c =>
                c is >= 'a' and <= 'z' or
                     >= '0' and <= '9' or
                     '-' or '_'))
        {
            throw new ArgumentException(
                "Invalid resource identifier.");
        }

        return value;
    }
}