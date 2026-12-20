using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class LocalOperatorAuthenticationTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        ExternalProviderRequestGuard guard,
        bool configureCredential = true)
    {
        var settings =
            SyntheticIntegrationTestHost.CreateSettings();

        if (!configureCredential)
        {
            settings.Remove(
                LocalOperatorAuthenticationHandler
                    .CredentialDigestConfigurationKey);
        }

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

    private static HttpClient CreateAnonymousClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress =
                    new Uri("https://localhost"),

                AllowAutoRedirect = false
            });
    }

    [Theory]
    [InlineData("GET", "/test/usage")]
    [InlineData(
        "GET",
        "/test/usage/11111111-1111-1111-1111-111111111111")]
    [InlineData(
        "GET",
        "/test/usage/11111111-1111-1111-1111-111111111111/cost")]
    [InlineData("POST", "/test/cto/delegate")]
    [InlineData("POST", "/test/workflows/incident")]
    public async Task AnonymousRequestsAreDenied(
        string method,
        string path)
    {
        var ct = TestContext.Current.CancellationToken;

        var guard = new ExternalProviderRequestGuard();

        await using var factory = CreateFactory(guard);

        using var client =
            CreateAnonymousClient(factory);

        using var request = new HttpRequestMessage(
            new HttpMethod(method),
            path);

        if (method == "POST")
        {
            request.Content = JsonContent.Create(new
            {
                Objective = "Synthetic objective",
                IncidentDetails = "Synthetic incident"
            });
        }

        using var response =
            await client.SendAsync(request, ct);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Equal(0, guard.RequestCount);
    }

    [Theory]
    [InlineData("Bearer invalid")]
    [InlineData("Basic invalid")]
    [InlineData("Bearer ")]
    public async Task MalformedCredentialsAreDenied(
        string authorization)
    {
        var ct = TestContext.Current.CancellationToken;

        var guard = new ExternalProviderRequestGuard();

        await using var factory = CreateFactory(guard);

        using var client =
            CreateAnonymousClient(factory);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/test/usage");

        request.Headers.TryAddWithoutValidation(
            "Authorization",
            authorization);

        using var response =
            await client.SendAsync(request, ct);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task WrongCredentialIsDenied()
    {
        var ct = TestContext.Current.CancellationToken;

        var guard = new ExternalProviderRequestGuard();

        await using var factory = CreateFactory(guard);

        using var client =
            CreateAnonymousClient(factory);

        client.DefaultRequestHeaders
            .TryAddWithoutValidation(
                "Authorization",
                $"Bearer {new string('B', 64)}");

        using var response = await client.GetAsync(
            "/test/usage",
            ct);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task MultipleCredentialsAreDenied()
    {
        var ct = TestContext.Current.CancellationToken;

        var guard = new ExternalProviderRequestGuard();

        await using var factory = CreateFactory(guard);

        using var client =
            CreateAnonymousClient(factory);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/test/usage");

        request.Headers.TryAddWithoutValidation(
            "Authorization",
            new[]
            {
                $"Bearer {SyntheticIntegrationTestHost.OperatorToken}",
                $"Bearer {SyntheticIntegrationTestHost.OperatorToken}"
            });

        using var response =
            await client.SendAsync(request, ct);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task MissingCredentialConfigurationDeniesAccess()
    {
        var ct = TestContext.Current.CancellationToken;

        var guard = new ExternalProviderRequestGuard();

        await using var factory =
            CreateFactory(
                guard,
                configureCredential: false);

        using var client =
            SyntheticIntegrationTestHost
                .CreateOperatorClient(factory);

        using var response =
            await client.GetAsync("/test/usage", ct);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task ValidOperatorCredentialAllowsAccess()
    {
        var ct = TestContext.Current.CancellationToken;

        var guard = new ExternalProviderRequestGuard();

        await using var factory = CreateFactory(guard);

        using var client =
            SyntheticIntegrationTestHost
                .CreateOperatorClient(factory);

        using var response =
            await client.GetAsync("/test/usage", ct);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task OperatorCannotAcquireEmployeeIdentityFromHeaders()
    {
        var guard = new ExternalProviderRequestGuard();

        await using var factory = CreateFactory(guard);

        using var scope = factory.Services.CreateScope();

        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider
        };

        context.Request.Scheme = "https";

        context.Request.Headers["Authorization"] =
            $"Bearer {SyntheticIntegrationTestHost.OperatorToken}";

        context.Request.Headers["X-Employee-Id"] =
            "synthetic-employee-cto";

        context.Request.Headers["X-Role"] = "CTO";

        var result = await context.AuthenticateAsync(
            LocalOperatorAuthenticationHandler.SchemeName);

        Assert.True(result.Succeeded);

        Assert.NotNull(result.Principal);

        var principal = result.Principal;

        Assert.Equal(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            principal.FindFirstValue(
                ClaimTypes.NameIdentifier));

        Assert.False(principal.IsInRole("CTO"));

        Assert.DoesNotContain(
            principal.Claims,
            claim =>
                claim.Value == "synthetic-employee-cto");

        Assert.Equal(0, guard.RequestCount);
    }
}