using System.ClientModel.Primitives;
using System.Xml.Linq;
using AI.OpenAI;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;
using AgentEvaluationTests.Infrastructure;
using AgentEvaluationTests.Usage;
using Organization.Application.Services.Financial;

namespace AgentEvaluationTests.Architecture;

public sealed class ProviderCompositionArchitectureTests
{
    [Fact]
    public void ProviderAndHostProjectDependenciesRespectTheAdapterBoundary()
    {
        var root = FindRepositoryRoot();
        var providerProject = XDocument.Load(
            Path.Combine(root, "src", "AI.OpenAI", "AI.OpenAI.csproj"));
        var webApiProject = XDocument.Load(
            Path.Combine(root, "src", "Agents.WebAPI", "Agents.WebAPI.csproj"));

        var providerReferences = providerProject
            .Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include") ?? "")
            .ToArray();
        var providerPackages = PackageNames(providerProject);
        var webApiReferences = webApiProject
            .Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include") ?? "")
            .ToArray();
        var webApiPackages = PackageNames(webApiProject);

        Assert.Equal(2, providerReferences.Length);
        Assert.Contains(@"..\Organization.Application\Organization.Application.csproj", providerReferences);
        Assert.Contains(@"..\Organization.Contracts\Organization.Contracts.csproj", providerReferences);
        Assert.Contains("OpenAI", providerPackages);
        Assert.Contains("Microsoft.Extensions.AI.OpenAI", providerPackages);
        Assert.Contains(
            webApiReferences,
            reference => reference.Contains("AI.OpenAI.csproj", StringComparison.Ordinal));
        Assert.DoesNotContain(
            webApiPackages,
            package => package.Contains("OpenAI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ProviderRegistrationUsesInjectedTransportAndEnforcesTier()
    {
        var handler = new SyntheticOpenAIResponseHandler(
        [
            (SyntheticOpenAIResponses.Completion(), "application/json")
        ]);
        var services = new ServiceCollection();
        services.AddOpenAIProviderClients(
            ["CTO"],
            _ => new OpenAIProviderSettings("gpt-6-luna", "synthetic-test-key"));
        services.AddSingleton(new OutputTokenLimitPolicy(2048));
        services.RemoveAll<OpenAIClientOptions>();
        services.AddSingleton(new OpenAIClientOptions
        {
            RetryPolicy = new System.ClientModel.Primitives.ClientRetryPolicy(0),
            Transport = new HttpClientPipelineTransport(
                new HttpClient(handler, disposeHandler: false))
        });

        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredKeyedService<
            OpenAIProcessingTierChatClient>("CTO");

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic provider composition test.")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Synthetic response", response.Text);
        OpenAIProcessingTierTests.AssertRequest(
            Assert.Single(handler.Requests),
            streaming: false);
        Assert.Null(provider.GetService<IChatClient>());
    }

    private static string[] PackageNames(XDocument project) =>
        project.Descendants("PackageReference")
            .Select(reference => (string?)reference.Attribute("Include") ?? "")
            .ToArray();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
               && !File.Exists(Path.Combine(
                   directory.FullName,
                   "src",
                   "AI.OpenAI",
                   "AI.OpenAI.csproj")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new DirectoryNotFoundException(
                "Could not locate the repository root from the test output directory.");
    }
}
