using Agents.WebAPI.Security;

namespace AgentEvaluationTests.Security;

public sealed class RepositoryCredentialSourceTests
{
    [Fact]
    public void FixedEnvironmentNameIsTheOnlyLookup()
    {
        var names = new List<string>();
        const string canary = "synthetic_credential_source_001";
        var source = new EnvironmentRepositoryReadCredentialSource(name =>
        {
            names.Add(name);
            return name == "AIORG_REPOSITORY_READ_TOKEN" ? canary : null;
        });

        Assert.Equal(canary, source.ReadCredential());
        Assert.Equal(new[] { "AIORG_REPOSITORY_READ_TOKEN" }, names);
        Assert.Empty(typeof(EnvironmentRepositoryReadCredentialSource)
            .GetMethod(nameof(EnvironmentRepositoryReadCredentialSource.ReadCredential))!
            .GetParameters());
    }

    [Fact]
    public void MissingSyntheticEnvironmentValueIsNotReplaced()
    {
        var names = new List<string>();
        var source = new EnvironmentRepositoryReadCredentialSource(name =>
        {
            names.Add(name);
            return null;
        });

        Assert.Null(source.ReadCredential());
        Assert.Equal(new[] { "AIORG_REPOSITORY_READ_TOKEN" }, names);
    }
}
