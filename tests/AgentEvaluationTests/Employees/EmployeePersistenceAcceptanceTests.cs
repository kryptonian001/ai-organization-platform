using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Employees;
using Organization.Domain.Employees;
using Organization.Infrastructure.Employees;
using System.Text.Json;

namespace AgentEvaluationTests.Employees;

public sealed class EmployeePersistenceAcceptanceTests : IDisposable
{
    private readonly DirectoryInfo _directory =
        Directory.CreateTempSubdirectory("emp-001-");

    private sealed record EmployeeRecord(
        string Id,
        string Role,
        bool IsActive);

    private static EmployeeRecord[] CreateEmployees() =>
    [
        new("synthetic-employee-cto", "CTO", true),
        new("synthetic-employee-sre", "SRE", true),
        new("synthetic-employee-software", "SoftwareEngineer", true),
        new("synthetic-employee-qa", "QAEngineer", true)
    ];

    private string WriteManifest(
        EmployeeRecord[]? employees = null,
        string organizationId = "synthetic-organization")
    {
        var path = Path.Combine(
            _directory.FullName,
            "employees.json");

        var manifest = new
        {
            OrganizationId = organizationId,
            Employees = employees ?? CreateEmployees()
        };

        File.WriteAllText(
            path,
            JsonSerializer.Serialize(manifest));

        return path;
    }

    [Fact]
    public void ValidManifestLoadsFourUniqueEmployees()
    {
        var path = WriteManifest();

        var directory =
            new JsonEmployeeDirectoryStore(path).Load();

        Assert.Equal(
            "synthetic-organization",
            directory.OrganizationId);

        Assert.Equal(4, directory.Employees.Count);

        Assert.Equal(
            4,
            directory.Employees
                .Select(e => e.Id)
                .Distinct(StringComparer.Ordinal)
                .Count());

        foreach (var expected in CreateEmployees())
        {
            var employee =
                directory.RequireActive(expected.Role);

            Assert.Equal(expected.Id, employee.Id);
            Assert.True(employee.IsActive);
        }
    }

    [Fact]
    public void IndependentStoresPreserveEmployeeIdentities()
    {
        var path = WriteManifest();

        var first =
            new JsonEmployeeDirectoryStore(path).Load();

        var second =
            new JsonEmployeeDirectoryStore(path).Load();

        Assert.NotSame(first, second);

        Assert.Equal(
            first.OrganizationId,
            second.OrganizationId);

        foreach (var expected in CreateEmployees())
        {
            Assert.Equal(
                expected.Id,
                first.RequireActive(expected.Role).Id);

            Assert.Equal(
                expected.Id,
                second.RequireActive(expected.Role).Id);
        }
    }

    [Theory]
    [InlineData("duplicate-id")]
    [InlineData("duplicate-role")]
    [InlineData("missing-role")]
    public void InvalidEmployeeCollectionsAreRejected(
        string scenario)
    {
        var employees = CreateEmployees();

        switch (scenario)
        {
            case "duplicate-id":
                employees[1] = employees[1] with
                {
                    Id = employees[0].Id
                };
                break;

            case "duplicate-role":
                employees[1] = employees[1] with
                {
                    Role = employees[0].Role
                };
                break;

            case "missing-role":
                employees = employees[..3];
                break;
        }

        var path = WriteManifest(employees);

        Assert.Throws<ArgumentException>(() =>
            new JsonEmployeeDirectoryStore(path).Load());
    }

    [Fact]
    public void MissingManifestIsRejected()
    {
        var path = Path.Combine(
            _directory.FullName,
            "missing.json");

        Assert.Throws<FileNotFoundException>(() =>
            new JsonEmployeeDirectoryStore(path).Load());
    }

    [Fact]
    public void MalformedManifestIsRejected()
    {
        var path = WriteManifest();

        File.WriteAllText(path, "{ invalid json");

        Assert.ThrowsAny<JsonException>(() =>
            new JsonEmployeeDirectoryStore(path).Load());
    }

    [Theory]
    [InlineData("""
        {"Employees":[]}
        """)]
    [InlineData("""
        {"OrganizationId":"org","OrganizationId":"other","Employees":[]}
        """)]
    [InlineData("""
        {"OrganizationId":"org","Employees":[],"Unexpected":true}
        """)]
    public void InvalidManifestPropertiesAreRejected(
        string json)
    {
        var path = WriteManifest();

        File.WriteAllText(path, json);

        Assert.Throws<InvalidDataException>(() =>
            new JsonEmployeeDirectoryStore(path).Load());
    }

    [Fact]
    public async Task IndependentHostsPreserveEmployeeIdentities()
    {
        var path = WriteManifest();

        EmployeeDirectory firstDirectory;

        using (var firstGuard =
               new ExternalProviderRequestGuard())
        {
            await using var firstHost =
                CreateHost(path, firstGuard);

            firstDirectory = VerifyActiveEmployees(
                firstHost.Services);

            Assert.Equal(0, firstGuard.RequestCount);
        }

        using var secondGuard =
            new ExternalProviderRequestGuard();

        await using var secondHost =
            CreateHost(path, secondGuard);

        var secondDirectory = VerifyActiveEmployees(
            secondHost.Services);

        Assert.NotSame(
            firstDirectory,
            secondDirectory);

        Assert.Equal(
            firstDirectory.OrganizationId,
            secondDirectory.OrganizationId);

        foreach (var expected in CreateEmployees())
        {
            Assert.Equal(
                firstDirectory.RequireActive(expected.Role).Id,
                secondDirectory.RequireActive(expected.Role).Id);
        }

        Assert.Equal(0, secondGuard.RequestCount);
    }

    [Fact]
    public async Task InactiveEmployeeIsDeniedWithoutProviderSend()
    {
        var employees = CreateEmployees();

        employees[0] = employees[0] with
        {
            IsActive = false
        };

        var path = WriteManifest(employees);

        using var guard =
            new ExternalProviderRequestGuard();

        await using var host =
            CreateHost(path, guard);

        var before = guard.RequestCount;

        var exception =
            Assert.Throws<InvalidOperationException>(() =>
                host.Services
                    .GetRequiredKeyedService<IChatClient>("CTO"));

        Assert.Contains(
            "Employee is inactive",
            exception.Message);

        Assert.Equal(before, guard.RequestCount);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task MismatchedEmployeeIdentityDeniesStartup()
    {
        var employees = CreateEmployees();

        employees[0] = employees[0] with
        {
            Id = "unauthorized-employee-cto"
        };

        var path = WriteManifest(employees);

        using var guard =
            new ExternalProviderRequestGuard();

        await using var host =
            CreateHost(path, guard);

        var before = guard.RequestCount;

        var exception =
            Assert.Throws<InvalidOperationException>(
                () => host.Services);

        Assert.Contains(
            "Employee identity mapping mismatch",
            exception.Message);

        Assert.Equal(before, guard.RequestCount);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task MismatchedOrganizationIdentityDeniesStartup()
    {
        var path = WriteManifest(
            organizationId: "unauthorized-organization");

        using var guard =
            new ExternalProviderRequestGuard();

        await using var host =
            CreateHost(path, guard);

        var exception =
            Assert.Throws<InvalidOperationException>(
                () => host.Services);

        Assert.Contains(
            "mismatch",
            exception.Message);

        Assert.Equal(0, guard.RequestCount);
    }

    private static EmployeeDirectory VerifyActiveEmployees(
        IServiceProvider services)
    {
        Assert.IsType<JsonEmployeeDirectoryStore>(
            services.GetRequiredService<IEmployeeDirectoryStore>());

        var directory =
            services.GetRequiredService<EmployeeDirectory>();

        Assert.Equal(4, directory.Employees.Count);

        foreach (var expected in CreateEmployees())
        {
            Assert.Equal(
                expected.Id,
                directory.RequireActive(expected.Role).Id);

            Assert.IsType<UsageTrackingChatClient>(
                services.GetRequiredKeyedService<IChatClient>(
                    expected.Role));
        }

        return directory;
    }

    private static WebApplicationFactory<Program> CreateHost(
        string manifestPath,
        ExternalProviderRequestGuard guard)
    {
        var settings =
            SyntheticIntegrationTestHost.CreateSettings();

        settings["Organization:EmployeeManifestPath"] =
            manifestPath;

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");

                builder.ConfigureAppConfiguration(
                    (_, configuration) =>
                    {
                        configuration.Sources.Clear();
                        configuration.AddInMemoryCollection(
                            settings);
                    });

                builder.ConfigureTestServices(services =>
                {
                    // Preserve the actual production registration.
                    var productionEmployeeStore =
                        services.Single(s =>
                            s.ServiceType ==
                            typeof(IEmployeeDirectoryStore));

                    SyntheticIntegrationTestHost
                        .RegisterSyntheticPricingScheduleValidator(
                            services);

                    SyntheticIntegrationTestHost
                        .RegisterSyntheticFinancialAuthority(
                            services, settings);

                    SyntheticIntegrationTestHost
                        .RegisterSyntheticEmployeeDirectoryStore(services);

                    SyntheticIntegrationTestHost
                        .RegisterSyntheticExecutionContext(
                            services);

                    SyntheticIntegrationTestHost
                        .RegisterSyntheticInputTokenBoundCalculator(
                            services);

                    SyntheticIntegrationTestHost
                        .RegisterTerminalHandler(
                            services, guard);

                    // Restore the production JSON store registration
                    // after the financial helper installs its stub.
                    services.RemoveAll<IEmployeeDirectoryStore>();
                    services.Add(productionEmployeeStore);
                });
            });
    }

    public void Dispose()
    {
        _directory.Delete(recursive: true);
    }
}