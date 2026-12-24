using System.Net.Http.Json;
using System.Security.Claims;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Delegation;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class DelegationAdmissionApplicationTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        ExternalProviderRequestGuard guard)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Development",
                    settings,
                    guard);
            });
    }

    private static void AssertNoAdmissionSideEffects(
        WebApplicationFactory<Program> factory,
        ExternalProviderRequestGuard guard)
    {
        Assert.Empty(factory.Services
            .GetRequiredService<IExecutionLifecycleStore>()
            .GetAll());
        Assert.Empty(factory.Services
            .GetRequiredService<IUsageRecorder>()
            .GetRecords());
        Assert.Equal(0, guard.RequestCount);
    }

    private static async Task<DefaultHttpContext> CreateContextAsync(
        WebApplicationFactory<Program> factory,
        IServiceScope scope,
        string? credential,
        ClaimsPrincipal? principal = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider
        };
        context.Request.Scheme = "https";
        context.Request.IsHttps = true;

        if (credential is not null)
        {
            context.Request.Headers.Authorization =
                $"Bearer {credential}";
        }

        if (principal is not null)
        {
            context.User = principal;
        }

        await context.AuthenticateAsync(
            LocalOperatorAuthenticationHandler.SchemeName);

        return context;
    }

    [Fact]
    public async Task OverloadWithoutOriginIsRejectedBeforeSideEffects()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider
            .GetRequiredService<IDelegationService>();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteAsync(new DelegationRequest("Synthetic objective."), ct));

        Assert.Equal("Trusted initiating operator is required.", exception.Message);
        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task NullExplicitOriginIsRejectedBeforeSideEffects()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider
            .GetRequiredService<IDelegationService>();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ExecuteAsync(
                new DelegationRequest("Synthetic objective."),
                null!,
                ct));

        Assert.Equal("origin", exception.ParamName);
        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task CorrectLookingOriginWithoutHttpContextIsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        var previous = accessor.HttpContext;
        accessor.HttpContext = null;

        try
        {
            var service = scope.ServiceProvider
                .GetRequiredService<IDelegationService>();
            var origin = new AdvisoryExecutionOrigin(
                LocalOperatorAuthenticationHandler.OperatorSubject,
                AdvisoryExecutionPurpose.Delegation);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Synthetic objective."),
                    origin,
                    ct));

            Assert.Equal("Trusted initiating operator is required.", exception.Message);
        }
        finally
        {
            accessor.HttpContext = previous;
        }

        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task IncorrectInitiatingPrincipalIsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        var previous = accessor.HttpContext;

        try
        {
            var context = await CreateContextAsync(
                factory,
                scope,
                SyntheticIntegrationTestHost.OperatorToken);
            accessor.HttpContext = context;

            var service = scope.ServiceProvider
                .GetRequiredService<IDelegationService>();
            var origin = new AdvisoryExecutionOrigin(
                "attacker",
                AdvisoryExecutionPurpose.Delegation);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Synthetic objective."),
                    origin,
                    ct));

            Assert.Equal("Trusted initiating operator is required.", exception.Message);
        }
        finally
        {
            accessor.HttpContext = previous;
        }

        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task NonDelegationPurposeIsRejectedBeforeAuthentication()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider
            .GetRequiredService<IDelegationService>();
        var origin = new AdvisoryExecutionOrigin(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            AdvisoryExecutionPurpose.IncidentInvestigation);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ExecuteAsync(
                new DelegationRequest("Synthetic objective."),
                origin,
                ct));

        Assert.Equal("origin", exception.ParamName);
        Assert.Equal("Invalid delegation execution purpose. (Parameter 'origin')", exception.Message);
        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task MissingHttpCredentialsAreRejectedDespiteMatchingOrigin()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        var previous = accessor.HttpContext;

        try
        {
            var context = await CreateContextAsync(factory, scope, null);
            accessor.HttpContext = context;

            var service = scope.ServiceProvider
                .GetRequiredService<IDelegationService>();
            var origin = new AdvisoryExecutionOrigin(
                LocalOperatorAuthenticationHandler.OperatorSubject,
                AdvisoryExecutionPurpose.Delegation);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Synthetic objective."),
                    origin,
                    ct));

            Assert.Equal("Trusted initiating operator is required.", exception.Message);
        }
        finally
        {
            accessor.HttpContext = previous;
        }

        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task InvalidHttpCredentialsAreRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        var previous = accessor.HttpContext;

        try
        {
            var context = await CreateContextAsync(
                factory,
                scope,
                new string('B', 64));
            accessor.HttpContext = context;

            var service = scope.ServiceProvider
                .GetRequiredService<IDelegationService>();
            var origin = new AdvisoryExecutionOrigin(
                LocalOperatorAuthenticationHandler.OperatorSubject,
                AdvisoryExecutionPurpose.Delegation);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Synthetic objective."),
                    origin,
                    ct));

            Assert.Equal("Trusted initiating operator is required.", exception.Message);
        }
        finally
        {
            accessor.HttpContext = previous;
        }

        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task FabricatedClaimsPrincipalWithoutValidCredentialsIsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        var previous = accessor.HttpContext;

        try
        {
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier,
                    LocalOperatorAuthenticationHandler.OperatorSubject)],
                "Fabricated");
            var principal = new ClaimsPrincipal(identity);
            var context = await CreateContextAsync(
                factory,
                scope,
                null,
                principal);
            accessor.HttpContext = context;

            var service = scope.ServiceProvider
                .GetRequiredService<IDelegationService>();
            var origin = new AdvisoryExecutionOrigin(
                LocalOperatorAuthenticationHandler.OperatorSubject,
                AdvisoryExecutionPurpose.Delegation);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(
                    new DelegationRequest("Synthetic objective."),
                    origin,
                    ct));

            Assert.Equal("Trusted initiating operator is required.", exception.Message);
        }
        finally
        {
            accessor.HttpContext = previous;
        }

        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task PreCancellationPreventsAdmissionAndDispatch()
    {
        var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider
            .GetRequiredService<IDelegationService>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.ExecuteAsync(
                new DelegationRequest("Synthetic objective."),
                new AdvisoryExecutionOrigin(
                    LocalOperatorAuthenticationHandler.OperatorSubject,
                    AdvisoryExecutionPurpose.Delegation),
                cancellation.Token));

        AssertNoAdmissionSideEffects(factory, guard);
    }

    [Fact]
    public async Task ActualHostResolvesAuthenticatedServiceAndOllamaDelegationSucceeds()
    {
        var plan = DelegationDataForHttp.CreatePlan();
        var queue = new Queue<HttpResponseMessage>(
        [
            SyntheticOllamaResponses.Completion(System.Text.Json.JsonSerializer.Serialize(plan)),
            SyntheticOllamaResponses.Completion("Synthetic SRE findings"),
            SyntheticOllamaResponses.Completion("Synthetic CTO assessment")
        ]);
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(queue.Dequeue()));

        await using var factory = OllamaTestHost.Create(
            "Development",
            OllamaTestHost.LocalSettings(),
            terminal);
        OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);

        AssertAuthenticatedComposition(factory);

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic Ollama incident."),
            TestContext.Current.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, body);
        Assert.Equal(3, terminal.SendCount);

        var lifecycle = Assert.Single(factory.Services
            .GetRequiredService<IExecutionLifecycleStore>()
            .GetAll());
        Assert.Equal(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            lifecycle.InitiatingPrincipal);
        Assert.Equal(
            Organization.Domain.Executions.ExecutionLifecycleStatus.Completed,
            lifecycle.State.Status);
    }

    [Fact]
    public async Task ActualHostResolvesAuthenticatedServiceAndOpenAiDelegationSucceeds()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var plan = DelegationDataForHttp.CreatePlan();
        transport.EnqueueJson(
            SyntheticOpenAIResponses.Completion(
                content: System.Text.Json.JsonSerializer.Serialize(plan)),
            requestId: "sec005_plan");
        transport.EnqueueJson(
            SyntheticOpenAIResponses.Completion(content: "Synthetic SRE findings"),
            requestId: "sec005_sre");
        transport.EnqueueJson(
            SyntheticOpenAIResponses.Completion(content: "Synthetic CTO assessment"),
            requestId: "sec005_assessment");

        var settings = SyntheticIntegrationTestHost.CreateSettings();
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Development",
                    settings);
                builder.ConfigureTestServices(services =>
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(
                        services,
                        transport));
            });

        AssertAuthenticatedComposition(factory);

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic OpenAI incident."),
            TestContext.Current.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, body);
        Assert.Equal(3, transport.SendCount);

        var lifecycle = Assert.Single(factory.Services
            .GetRequiredService<IExecutionLifecycleStore>()
            .GetAll());
        Assert.Equal(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            lifecycle.InitiatingPrincipal);
        Assert.Equal(
            Organization.Domain.Executions.ExecutionLifecycleStatus.Completed,
            lifecycle.State.Status);
    }

    private static void AssertAuthenticatedComposition(
        WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();

        var services = scope.ServiceProvider
            .GetServices<IDelegationService>()
            .ToArray();

        Assert.Single(services);

        Assert.IsType<AuthenticatedDelegationService>(
            services[0]);

        Assert.Null(
            scope.ServiceProvider.GetService<DelegationService>());

        Assert.IsType<AuthenticatedDelegationService>(
            scope.ServiceProvider
                .GetRequiredService<IDelegationService>());
    }

    private static class DelegationDataForHttp
    {
        public static DelegationPlan CreatePlan() =>
            new(
                "Investigate the synthetic incident.",
                "Use one bounded SRE assignment.",
                true,
                [
                    new EmployeeAssignment(
                        1,
                        "SRE",
                        "Investigate synthetic incident",
                        "Document deterministic findings.",
                        ["Record findings"],
                        ["Do not modify production systems"])
                ]);
    }
}
