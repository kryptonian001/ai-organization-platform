using Organization.Application.Security;

namespace Agents.WebAPI.Security;

internal enum RepositoryRevisionProbeOutcome
{
    Found = 1,
    NotFound
}

internal interface IRepositoryRevisionProbe
{
    Task<RepositoryRevisionProbeOutcome> ProbeAsync(ResourceReadRequest request, string credential,CancellationToken cancellationToken);
}