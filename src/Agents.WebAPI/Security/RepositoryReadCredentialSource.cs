namespace Agents.WebAPI.Security;

internal interface IRepositoryReadCredentialSource
{
    string? ReadCredential();
}

internal sealed class EnvironmentRepositoryReadCredentialSource(
    Func<string, string?>? environmentLookup = null)
    : IRepositoryReadCredentialSource
{
    internal const string VariableName =
        "AIORG_REPOSITORY_READ_TOKEN";

    public string? ReadCredential()
    {
        return environmentLookup is null
            ? Environment.GetEnvironmentVariable(VariableName)
            : environmentLookup(VariableName);
    }
}