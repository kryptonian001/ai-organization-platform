using System.Reflection;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Extensions;
using AI.Ollama;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Xunit;
using AI.Ollama.Transport;

namespace AgentEvaluationTests.Security;

// Covers supported DI and public-API access paths only; arbitrary in-process code is out of scope.
[Trait("Acceptance", "OLLAMA_R1_SECURITY_001")]
public sealed class OllamaRawTransportExposureTests
{
    private static readonly string[] AgentKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    [Fact]
    public async Task ActualHostRegistersNoResolvableOllamaTerminalOrGate()
    {
        var registrations = new List<ServiceDescriptor>();
        await using var factory = OllamaTestHost.CreateForRegistrationInspection(
            "Development", OllamaTestHost.LocalSettings(), registrations);
        var services = factory.Services;

        var providerAssembly = typeof(OllamaChatClient).Assembly;
        var providerRegistrations = registrations
            .Where(descriptor =>
                descriptor.ServiceType.Assembly == providerAssembly ||
                ImplementationType(descriptor)?.Assembly == providerAssembly)
            .Select(descriptor => descriptor.ServiceType);
        Assert.Equal([typeof(OllamaExecutionQuota)], providerRegistrations);
        Assert.DoesNotContain(registrations, descriptor =>
            descriptor.ServiceType == typeof(OllamaClientConstructionOverride) ||
            descriptor.ServiceType == typeof(OllamaTerminalFactory));
        Assert.Null(services.GetService<OllamaClientConstructionOverride>());
        Assert.Null(services.GetService(typeof(OllamaTerminalFactory)));
        Assert.Null(services.GetService<SocketsHttpHandler>());
        Assert.Null(services.GetService<OllamaRequestGateHandler>());
        Assert.Null(services.GetService<OllamaChatClient>());
        Assert.DoesNotContain(services.GetServices<HttpMessageHandler>(),
            handler => handler is SocketsHttpHandler or OllamaRequestGateHandler);
        foreach (var key in AgentKeys)
        {
            Assert.Null(services.GetKeyedService<HttpMessageHandler>(key));
            Assert.Null(services.GetKeyedService<HttpClient>(key));
            Assert.Null(services.GetKeyedService<OllamaChatClient>(key));
        }
    }

    [Fact]
    public async Task ActualHostKeyedClientsDoNotExposeNativeClientOrHttpTransport()
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development", OllamaTestHost.LocalSettings(), terminal);
        OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);
        Type[] prohibited =
        [
            typeof(OpenAI.OpenAIClient),
            typeof(OpenAI.Chat.ChatClient),
            typeof(HttpClient),
            typeof(HttpMessageInvoker),
            typeof(HttpMessageHandler),
            typeof(SocketsHttpHandler),
            typeof(OllamaRequestGateHandler)
        ];

        foreach (var key in AgentKeys)
        {
            var client = factory.Services.GetRequiredKeyedService<IChatClient>(key);
            Assert.IsType<UsageTrackingChatClient>(client);
            var adapter = Assert.IsType<OllamaChatClient>(
                client.GetService(typeof(OllamaChatClient)));

            Assert.All(prohibited, type =>
            {
                Assert.Null(client.GetService(type));
                Assert.Null(adapter.GetService(type));
            });
        }
    }

    [Fact]
    public void OllamaAdapterHasNoPublicConstructorAcceptingRawTransport()
    {
        var publicConstructor = Assert.Single(typeof(OllamaChatClient).GetConstructors());
        Assert.Equal(
            [typeof(Func<Guid>), typeof(OllamaExecutionQuota)],
            publicConstructor.GetParameters().Select(parameter => parameter.ParameterType));

        var syntheticConstructor = typeof(OllamaChatClient).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            [typeof(Func<Guid>), typeof(OllamaExecutionQuota), typeof(HttpMessageHandler)]);
        Assert.NotNull(syntheticConstructor);
        Assert.True(syntheticConstructor.IsAssembly);
        Assert.True(typeof(OllamaTerminalFactory).IsNotPublic);
    }

    [Fact]
    public async Task ActualHostSyntheticTerminalRemainsBehindProductionRequestGate()
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development", OllamaTestHost.LocalSettings(), terminal);
        OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");

        var rejection = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Unadmitted synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("An admitted execution is required.", rejection.Message);
        Assert.Equal(0, terminal.SendCount);

        var executionId = Guid.NewGuid();
        var purpose = AdvisoryExecutionPurpose.IncidentInvestigation;
        var origin = new AdvisoryExecutionOrigin("local-human-operator", purpose);
        factory.Services.GetRequiredService<IExecutionLifecycleStore>().Start(
            executionId,
            purpose,
            new WorkItemSeed(
                factory.Services.GetRequiredService<EmployeeDirectory>().OrganizationId,
                "Synthetic admitted work"),
            origin);
        using (factory.Services.GetRequiredService<UsageExecutionContext>()
            .BeginAdvisoryScope(executionId, origin))
        {
            var response = await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Admitted synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("Synthetic Ollama response", response.Text);
        }
        Assert.Equal(OllamaPolicy.ChatCompletionEndpoint,
            Assert.Single(terminal.Requests).Uri);

        var subsequentRejection = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Unadmitted synthetic request after admission")],
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("An admitted execution is required.", subsequentRejection.Message);
        Assert.Equal(1, terminal.SendCount);
    }

    private static Type? ImplementationType(ServiceDescriptor descriptor) =>
        descriptor.IsKeyedService
            ? descriptor.KeyedImplementationType ??
              descriptor.KeyedImplementationInstance?.GetType()
            : descriptor.ImplementationType ??
              descriptor.ImplementationInstance?.GetType();
}
