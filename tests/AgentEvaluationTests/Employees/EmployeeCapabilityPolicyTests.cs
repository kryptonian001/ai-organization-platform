using AgentEvaluationTests.Infrastructure;
using Organization.Domain.Employees;

namespace AgentEvaluationTests.Employees;

public sealed class EmployeeCapabilityPolicyTests
{
    private static EmployeeDirectory CreateDirectory() =>
        new SyntheticEmployeeDirectoryStore().Load();

    [Theory]
    [InlineData(EmployeeRole.CTO)]
    [InlineData(EmployeeRole.SRE)]
    [InlineData(EmployeeRole.SoftwareEngineer)]
    [InlineData(EmployeeRole.QAEngineer)]
    public void EmployeeHasOnlyExpectedCapabilities(
        EmployeeRole role)
    {
        var directory = CreateDirectory();

        var employee =
            directory.RequireActive(role.ToString());

        var expected = GetExpectedCapabilities(role);

        foreach (var capability in
                 Enum.GetValues<EmployeeCapability>())
        {
            var actual =
                EmployeeCapabilityPolicy.IsEligible(
                    directory,
                    directory.OrganizationId,
                    employee.Id,
                    employee.AgentKey,
                    capability);

            Assert.Equal(
                expected.Contains(capability),
                actual);
        }
    }

    [Theory]
    [InlineData("unknown-organization",
        "synthetic-employee-cto", "CTO")]
    [InlineData("synthetic-organization",
        "unknown-employee", "CTO")]
    [InlineData("synthetic-organization",
        "synthetic-employee-cto", "UnknownAgent")]
    [InlineData("synthetic-organization",
        "synthetic-employee-cto", "cto")]
    [InlineData("synthetic-organization",
        "synthetic-employee-cto", "SoftwareEngineer")]
    [InlineData(null, "synthetic-employee-cto", "CTO")]
    [InlineData("synthetic-organization", null, "CTO")]
    [InlineData("synthetic-organization",
        "synthetic-employee-cto", null)]
    public void InvalidOrMismatchedIdentitiesAreDenied(
        string? organizationId,
        string? employeeId,
        string? agentKey)
    {
        var directory = CreateDirectory();

        Assert.False(
            EmployeeCapabilityPolicy.IsEligible(
                directory,
                organizationId,
                employeeId,
                agentKey,
                EmployeeCapability.ReadAssignedContext));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    public void UndefinedCapabilitiesAreDenied(
        int capability)
    {
        var directory = CreateDirectory();

        Assert.False(
            EmployeeCapabilityPolicy.IsEligible(
                directory,
                directory.OrganizationId,
                "synthetic-employee-cto",
                "CTO",
                (EmployeeCapability)capability));
    }

    [Fact]
    public void MissingDirectoryIsDenied()
    {
        Assert.False(
            EmployeeCapabilityPolicy.IsEligible(
                null,
                "synthetic-organization",
                "synthetic-employee-cto",
                "CTO",
                EmployeeCapability.ReadAssignedContext));
    }

    [Fact]
    public void InactiveEmployeeHasNoEligibleCapabilities()
    {
        var original = CreateDirectory();

        var employees = original.Employees
            .Select(e => new Employee(
                e.Id,
                e.Role,
                e.Role != EmployeeRole.CTO &&
                e.Role != EmployeeRole.CTO && e.IsActive,
                e.ConfiguredCapabilities));

        var directory = new EmployeeDirectory(
            original.OrganizationId,
            employees);

        foreach (var capability in
                 Enum.GetValues<EmployeeCapability>())
        {
            Assert.False(
                EmployeeCapabilityPolicy.IsEligible(
                    directory,
                    directory.OrganizationId,
                    "synthetic-employee-cto",
                    "CTO",
                    capability));
        }
    }

    private static HashSet<EmployeeCapability>
        GetExpectedCapabilities(EmployeeRole role)
    {
        var expected = new HashSet<EmployeeCapability>
        {
            EmployeeCapability.ReadAssignedContext,
            EmployeeCapability.ReadAssignedEvidence,
            EmployeeCapability.RequestEscalation
        };

        switch (role)
        {
            case EmployeeRole.CTO:
                expected.UnionWith(
                [
                    EmployeeCapability.ClassifyIncident,
                    EmployeeCapability.ProposeAssignments,
                    EmployeeCapability.AssessReleaseReadiness
                ]);
                break;

            case EmployeeRole.SRE:
                expected.UnionWith(
                [
                    EmployeeCapability.ReadWebsiteDiagnostics,
                    EmployeeCapability.ReportIncidentFindings
                ]);
                break;

            case EmployeeRole.SoftwareEngineer:
                expected.UnionWith(
                [
                    EmployeeCapability.ReadApprovedRepositoryRevision,
                    EmployeeCapability.ProposeRemediation,
                    EmployeeCapability.ApplyIsolatedRemediation,
                    EmployeeCapability.RunImplementationChecks
                ]);
                break;

            case EmployeeRole.QAEngineer:
                expected.UnionWith(
                [
                    EmployeeCapability.ReadApprovedRepositoryRevision,
                    EmployeeCapability.ReviewCandidateDiff,
                    EmployeeCapability.RunIndependentValidationChecks,
                    EmployeeCapability.RecordValidationEvidence
                ]);
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(role));
        }

        return expected;
    }

    [Fact]
    public void ConfiguredCapabilitiesAreDefensivelyCopied()
    {
        EmployeeCapability[] capabilities =
        [
            EmployeeCapability.ReadAssignedContext
        ];

        var employee = new Employee(
            "employee-001",
            EmployeeRole.CTO,
            true,
            capabilities);

        capabilities[0] =
            EmployeeCapability.ProposeAssignments;

        IReadOnlySet<EmployeeCapability> configuredCapabilities =
            employee.ConfiguredCapabilities;

        Assert.Contains(
            EmployeeCapability.ReadAssignedContext,
            configuredCapabilities);

        Assert.DoesNotContain(
            EmployeeCapability.ProposeAssignments,
            configuredCapabilities);
    }

    [Fact]
    public void UndefinedConfiguredCapabilityIsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            new Employee(
                "employee-001",
                EmployeeRole.CTO,
                true,
                [(EmployeeCapability)999]));
    }
}