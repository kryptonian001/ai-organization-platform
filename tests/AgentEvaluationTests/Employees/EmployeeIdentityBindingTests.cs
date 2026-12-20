using AgentEvaluationTests.Infrastructure;
using Organization.Application.Services.Employees;
using Organization.Contracts.Financial;
using Organization.Domain.Employees;
using Xunit;

namespace AgentEvaluationTests.Employees;

public sealed class EmployeeIdentityBindingTests
{
    private static BudgetIdentityMapping CreateMapping(
        EmployeeDirectory directory)
    {
        var mappings = directory.Employees.ToDictionary(
            employee => employee.AgentKey,
            employee => employee.Id,
            StringComparer.Ordinal);

        return new BudgetIdentityMapping(
            directory.OrganizationId,
            mappings,
            mappings.Keys);
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public void RegisteredEmployeeResolvesExactIdentity(
        string agentKey)
    {
        var directory =
            new SyntheticEmployeeDirectoryStore().Load();

        var mapping = CreateMapping(directory);

        var employee =
            EmployeeIdentityBinding.ResolveActive(
                directory,
                mapping,
                agentKey);

        Assert.Equal(
            SyntheticIntegrationTestHost
                .ExpectedEmployee(agentKey),
            employee.Id);

        Assert.Equal(agentKey, employee.AgentKey);

        Assert.True(employee.IsActive);
    }

    [Theory]
    [InlineData("CEO")]
    [InlineData("Unknown")]
    [InlineData("cto")]
    [InlineData("SRE ")]
    public void UnknownOrNoncanonicalAgentKeyIsDenied(
        string agentKey)
    {
        var directory =
            new SyntheticEmployeeDirectoryStore().Load();

        var mapping = CreateMapping(directory);

        Assert.Throws<InvalidOperationException>(() =>
            EmployeeIdentityBinding.ResolveActive(
                directory,
                mapping,
                agentKey));
    }

    [Fact]
    public void InactiveEmployeeIsDenied()
    {
        var original =
            new SyntheticEmployeeDirectoryStore().Load();

        var directory = new EmployeeDirectory(
            original.OrganizationId,
            original.Employees.Select(employee =>
                new Employee(
                    employee.Id,
                    employee.Role,
                    employee.Role != EmployeeRole.SRE,
                    employee.ConfiguredCapabilities)));

        var mapping = CreateMapping(directory);

        Assert.Throws<InvalidOperationException>(() =>
            EmployeeIdentityBinding.ResolveActive(
                directory,
                mapping,
                "SRE"));
    }

    [Fact]
    public void MismatchedEmployeeIdentityIsDenied()
    {
        var directory =
            new SyntheticEmployeeDirectoryStore().Load();

        var mappings = directory.Employees.ToDictionary(
            employee => employee.AgentKey,
            employee => employee.Id,
            StringComparer.Ordinal);

        mappings["CTO"] = "different-employee-id";

        var mapping = new BudgetIdentityMapping(
            directory.OrganizationId,
            mappings,
            mappings.Keys);

        Assert.Throws<InvalidOperationException>(() =>
            EmployeeIdentityBinding.ResolveActive(
                directory,
                mapping,
                "CTO"));
    }

    [Fact]
    public void MismatchedOrganizationIsDenied()
    {
        var directory =
            new SyntheticEmployeeDirectoryStore().Load();

        var mappings = directory.Employees.ToDictionary(
            employee => employee.AgentKey,
            employee => employee.Id,
            StringComparer.Ordinal);

        var mapping = new BudgetIdentityMapping(
            "different-organization",
            mappings,
            mappings.Keys);

        Assert.Throws<InvalidOperationException>(() =>
            EmployeeIdentityBinding.ResolveActive(
                directory,
                mapping,
                "CTO"));
    }
}