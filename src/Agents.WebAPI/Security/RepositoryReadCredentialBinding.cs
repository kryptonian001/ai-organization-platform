using Organization.Domain.Resources;

namespace Agents.WebAPI.Security;

internal sealed record RepositoryReadCredentialBinding
{
    public PilotResourceScope Scope { get; }

    public RepositoryReadCredentialBinding(
        PilotResourceScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        Scope = scope;
    }
}