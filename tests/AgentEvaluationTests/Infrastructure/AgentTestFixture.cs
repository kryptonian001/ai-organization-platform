using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Organization.Application.Interfaces.Usage;

using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Organization.Infrastructure.Usage;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Services.Delegation;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Services.Runtime;
using Organization.Infrastructure.Runtime;
using Organization.Domain.Employees;

namespace AgentEvaluationTests.Infrastructure;

public sealed class AgentTestFixture : IAsyncDisposable
{
    private readonly ServiceCollection _services = new();

    private readonly Dictionary<string, Mock<IChatClient>>
        _clients = new(StringComparer.Ordinal);

    public InMemoryUsageRecorder UsageRecorder { get; }
    = new();

    private ServiceProvider? _provider;
    private AsyncServiceScope? _scope;

    public InvocationTracker Tracker { get; } = new();

    public IExecutionLifecycleStore LifecycleStore =>
    (_provider ??
        throw new InvalidOperationException(
            "The fixture has not been built."))
    .GetRequiredService<IExecutionLifecycleStore>();

    public AgentTestFixture(EmployeeDirectory? employeeDirectory = null)
    {
        _services.AddLogging();

        _services.AddSingleton(
            employeeDirectory ?? new SyntheticEmployeeDirectoryStore().Load());

        _services.AddSingleton<TimeProvider>(
            TimeProvider.System);

        _services.AddSingleton<
            IExecutionLifecycleStore,
            InMemoryExecutionLifecycleStore>();

        _services.AddSingleton<
            ExecutionLifecycleRunner>();

        _services.AddScoped<
            IDelegationService,
            DelegationService>();

        _services.AddSingleton<UsageExecutionContext>();
        _services.AddSingleton<IUsageExecutionContext>(
            sp => sp.GetRequiredService<UsageExecutionContext>());
        _services.AddSingleton<IUsageRecorder>(UsageRecorder);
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
            (sp, _) =>
            {
                var trackedClient =
                    new UsageTrackingChatClient(
                        mockClient.Object,
                        sp.GetRequiredService<IUsageRecorder>(),
                        sp.GetRequiredService<
                            UsageExecutionContext>(),
                        employeeRole,
                        "Mock",
                        "test-model");

                return new ChatClientAgent(
                    trackedClient,
                    name: employeeRole,
                    instructions:
                        $"You are the {employeeRole}.");
            });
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