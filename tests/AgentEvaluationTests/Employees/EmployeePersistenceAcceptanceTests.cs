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
        bool IsActive,
        string[] Capabilities);

    private static EmployeeRecord CreateEmployeeRecord(
    string id,
    EmployeeRole role) =>
    new(
        id,
        role.ToString(),
        true,
        SyntheticEmployeeDirectoryStore
            .CapabilitiesFor(role)
            .Select(c => c.ToString())
            .ToArray());

    private static EmployeeRecord[] CreateEmployees() =>
    [
        CreateEmployeeRecord(
            "synthetic-employee-cto",
            EmployeeRole.CTO),

        CreateEmployeeRecord(
            "synthetic-employee-sre",
            EmployeeRole.SRE),

        CreateEmployeeRecord(
            "synthetic-employee-software",
            EmployeeRole.SoftwareEngineer),

        CreateEmployeeRecord(
            "synthetic-employee-qa",
            EmployeeRole.QAEngineer)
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
                    Role = employees[0].Role,
                    Capabilities = employees[0].Capabilities.ToArray()
                };
                break;

            case "missing-role":
                employees = employees[..3];
                break;
        }

        var path = WriteManifest(employees);

        Assert.Throws<ArgumentException>(() =>
            new JsonEmployeeDirectoryStore(path).Load());

        var exception = Assert.Throws<ArgumentException>(() => 
            new JsonEmployeeDirectoryStore(path).Load());

        if (scenario is "duplicate-role" or "missing-role")
        {
            Assert.Contains(
                "exactly one employee",
                exception.Message);
        }
        else if (scenario == "duplicate-id")
        {
            Assert.Contains(
                "Duplicate employee identities",
                exception.Message);
        }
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
            var employee =
                    directory.RequireActive(expected.Role);

            Assert.True(
                employee.ConfiguredCapabilities.SetEquals(
                    expected.Capabilities.Select(
                        name => Enum.Parse<EmployeeCapability>(name))));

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

    [Fact]
    public async Task ConfiguredCapabilitiesRestrictEligibility()
    {
        var employees = CreateEmployees();

        employees[0] = employees[0] with
        {
            Capabilities =
            [
                "ReadAssignedContext"
            ]
        };

        employees[1] = employees[1] with
        {
            Capabilities = []
        };

        var path = WriteManifest(employees);

        using var guard =
            new ExternalProviderRequestGuard();

        await using var host =
            CreateHost(path, guard);

        var directory =
            host.Services.GetRequiredService<EmployeeDirectory>();

        var cto = directory.RequireActive("CTO");

        Assert.True(
            EmployeeCapabilityPolicy.IsEligible(
                directory,
                directory.OrganizationId,
                cto.Id,
                cto.AgentKey,
                EmployeeCapability.ReadAssignedContext));

        Assert.False(
            EmployeeCapabilityPolicy.IsEligible(
                directory,
                directory.OrganizationId,
                cto.Id,
                cto.AgentKey,
                EmployeeCapability.ProposeAssignments));

        var sre = directory.RequireActive("SRE");

        Assert.Empty(sre.ConfiguredCapabilities);

        foreach (var capability in
                 Enum.GetValues<EmployeeCapability>())
        {
            Assert.False(
                EmployeeCapabilityPolicy.IsEligible(
                    directory,
                    directory.OrganizationId,
                    sre.Id,
                    sre.AgentKey,
                    capability));
        }

        Assert.False(
            EmployeeReportingPolicy.IsDelegationEligible(
                directory,
                directory.OrganizationId,
                cto.Id,
                cto.AgentKey,
                sre.Id,
                sre.AgentKey));

        Assert.Equal(0, guard.RequestCount);

        var qa = directory.RequireActive("QAEngineer");

        Assert.False(
            EmployeeReportingPolicy.IsDelegationEligible(
                directory,
                directory.OrganizationId,
                cto.Id,
                cto.AgentKey,
                qa.Id,
                qa.AgentKey));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("incorrect-case")]
    [InlineData("numeric-name")]
    [InlineData("duplicate")]
    [InlineData("cross-role")]
    [InlineData("missing")]
    [InlineData("not-array")]
    [InlineData("null")]
    public async Task InvalidCapabilitiesDenyApplicationStartup(
    string scenario)
    {
        var path = WriteManifest();

        var manifest =
            System.Text.Json.Nodes.JsonNode.Parse(
                File.ReadAllText(path))!.AsObject();

        var employee =
            manifest["Employees"]!.AsArray()[0]!.AsObject();

        switch (scenario)
        {
            case "unknown":
                employee["Capabilities"] =
                    JsonSerializer.SerializeToNode(
                        new[] { "UnknownCapability" });
                break;

            case "incorrect-case":
                employee["Capabilities"] =
                    JsonSerializer.SerializeToNode(
                        new[] { "readassignedcontext" });
                break;

            case "numeric-name":
                employee["Capabilities"] =
                    JsonSerializer.SerializeToNode(
                        new[] { "1" });
                break;

            case "duplicate":
                employee["Capabilities"] =
                    JsonSerializer.SerializeToNode(
                        new[]
                        {
                        "ReadAssignedContext",
                        "ReadAssignedContext"
                        });
                break;

            case "cross-role":
                employee["Capabilities"] =
                    JsonSerializer.SerializeToNode(
                        new[] { "ApplyIsolatedRemediation" });
                break;

            case "missing":
                employee.Remove("Capabilities");
                break;

            case "not-array":
                employee["Capabilities"] = "ReadAssignedContext";
                break;

            case "null":
                employee["Capabilities"] = null;
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(scenario));
        }

        File.WriteAllText(
            path,
            manifest.ToJsonString());

        using var guard =
            new ExternalProviderRequestGuard();

        await using var host =
            CreateHost(path, guard);

        if (scenario is "duplicate" or "cross-role")
        {
            Assert.Throws<ArgumentException>(
                () => host.Services);
        }
        else
        {
            Assert.Throws<InvalidDataException>(
                () => host.Services);
        }

        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task EmptyCapabilityRecipientDeniesDelegation()
    {
        var employees = CreateEmployees();

        employees[1] = employees[1] with
        {
            Capabilities = []
        };

        var path = WriteManifest(employees);

        using var guard =
            new ExternalProviderRequestGuard();

        await using var host =
            CreateHost(path, guard);

        var directory =
            host.Services.GetRequiredService<EmployeeDirectory>();

        var cto = directory.RequireActive("CTO");
        var sre = directory.RequireActive("SRE");
        var qa = directory.RequireActive("QAEngineer");

        // Establish that the CTO retains delegation eligibility.
        Assert.True(
            EmployeeCapabilityPolicy.IsEligible(
                directory,
                directory.OrganizationId,
                cto.Id,
                cto.AgentKey,
                EmployeeCapability.ProposeAssignments));

        Assert.True(sre.IsActive);
        Assert.Empty(sre.ConfiguredCapabilities);

        // Positive control: another valid direct report is eligible.
        Assert.True(
            EmployeeReportingPolicy.IsDelegationEligible(
                directory,
                directory.OrganizationId,
                cto.Id,
                cto.AgentKey,
                qa.Id,
                qa.AgentKey));

        // Denial must result from the recipient restriction.
        Assert.False(
            EmployeeReportingPolicy.IsDelegationEligible(
                directory,
                directory.OrganizationId,
                cto.Id,
                cto.AgentKey,
                sre.Id,
                sre.AgentKey));

        Assert.Equal(0, guard.RequestCount);
    }

    [Theory]
    [InlineData("employees.json", "gaawcity", "employee-")]
    [InlineData("employees.example.json",
    "example-organization", "example-employee-")]
    public void CheckedInManifestsLoadConfiguredEmployees(
    string filename,
    string expectedOrganizationId,
    string employeeIdPrefix)
    {
        DirectoryInfo? root =
            new DirectoryInfo(AppContext.BaseDirectory);

        while (root is not null &&
               !File.Exists(Path.Combine(
                   root.FullName,
                   "src",
                   "AIOrganizationPlatform.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);

        var path = Path.Combine(
            root.FullName,
            "configuration",
            "employees",
            filename);

        var directory =
            new JsonEmployeeDirectoryStore(path).Load();

        Assert.Equal(
            expectedOrganizationId,
            directory.OrganizationId);

        Assert.Equal(4, directory.Employees.Count);

        Assert.Equal(
            employeeIdPrefix + "001",
            directory.RequireActive("CTO").Id);

        Assert.Equal(
            employeeIdPrefix + "002",
            directory.RequireActive("SRE").Id);

        Assert.Equal(
            employeeIdPrefix + "003",
            directory.RequireActive("SoftwareEngineer").Id);

        Assert.Equal(
            employeeIdPrefix + "004",
            directory.RequireActive("QAEngineer").Id);

        foreach (var employee in directory.Employees)
        {
            Assert.True(
                employee.ConfiguredCapabilities.SetEquals(
                    SyntheticEmployeeDirectoryStore
                        .CapabilitiesFor(employee.Role)));
        }
    }

    public void Dispose()
    {
        _directory.Delete(recursive: true);
    }
}