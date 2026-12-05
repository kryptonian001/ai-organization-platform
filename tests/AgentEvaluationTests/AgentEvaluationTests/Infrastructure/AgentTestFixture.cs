using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Organization.Application.Services;
using Organization.Application.Services.Delegation;

namespace AgentEvaluationTests.Infrastructure;

public sealed class AgentTestFixture : IAsyncDisposable
{
    private readonly ServiceCollection _services = new();

    private readonly Dictionary<string, Mock<IChatClient>>
        _clients = new(StringComparer.Ordinal);

    private ServiceProvider? _provider;
    private AsyncServiceScope? _scope;

    public InvocationTracker Tracker { get; } = new();

    public AgentTestFixture()
    {
        _services.AddLogging();

        _services.AddScoped<
            IDelegationService,
            DelegationService>();
    }

    public void RegisterAgent(
        string employeeRole,
        Func<
            IEnumerable<ChatMessage>,
            ChatOptions?,
            CancellationToken,
            Task<ChatResponse>> responseHandler)
    {
        if (_provider is not null)
        {
            throw new InvalidOperationException(
                "The service provider has already been built.");
        }

        var mockClient = MockChatClientFactory.Create(
            employeeRole,
            Tracker,
            responseHandler);

        _clients.Add(employeeRole, mockClient);

        _services.AddKeyedSingleton<AIAgent>(
            employeeRole,
            (_, _) => new ChatClientAgent(
                mockClient.Object,
                name: employeeRole,
                instructions:
                    $"You are the {employeeRole}."));
    }

    public void RegisterTextAgent(
        string employeeRole,
        string response)
    {
        RegisterAgent(
            employeeRole,
            (_, _, _) => Task.FromResult(
                MockChatClientFactory.CreateResponse(response)));
    }

    public IDelegationService Build()
    {
        if (_provider is not null)
        {
            throw new InvalidOperationException(
                "The fixture has already been built.");
        }

        _provider = _services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

        _scope = _provider.CreateAsyncScope();

        return _scope.Value.ServiceProvider
            .GetRequiredService<IDelegationService>();
    }

    public Mock<IChatClient> GetMockClient(string employeeRole)
    {
        return _clients[employeeRole];
    }

    public async ValueTask DisposeAsync()
    {
        if (_scope is { } scope)
        {
            await scope.DisposeAsync();
        }

        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }
}