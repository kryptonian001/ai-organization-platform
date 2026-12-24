using Organization.Application.Security;

namespace Organization.Application.Interfaces.Security;

public interface IResourceReadTerminal
{
    Task<string> ReadAsync(
        ResourceReadRequest request,
        CancellationToken cancellationToken);
}