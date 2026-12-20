using AgentEvaluationTests.Infrastructure;
using Organization.Domain.Employees;

namespace AgentEvaluationTests.Employees;

public sealed class EmployeeReportingPolicyTests
{
    private static EmployeeDirectory CreateDirectory() =>
        new SyntheticEmployeeDirectoryStore().Load();

    [Fact]
    public void ReportingRelationshipsUseActualEmployeeIdentities()
    {
        Employee[] employees =
        [
            new("owner-appointed-cto",
                EmployeeRole.CTO,
                true,
                []),

            new("operations-001",
                EmployeeRole.SRE,
                true,
                []),

            new("engineering-001",
                EmployeeRole.SoftwareEngineer,
                true,
                []),

            new("quality-001",
                EmployeeRole.QAEngineer,
                true,
                [])
        ];

        var directory = new EmployeeDirectory(
            "test-organization",
            employees);

        foreach (var employee in directory.Employees)
        {
            var relationship =
                EmployeeReportingPolicy.GetRelationship(
                    directory,
                    directory.OrganizationId,
                    employee.Id);

            Assert.NotNull(relationship);

            Assert.Equal(
                directory.OrganizationId,
                relationship.OrganizationId);

            Assert.Equal(
                employee.Id,
                relationship.EmployeeId);

            if (employee.Role == EmployeeRole.CTO)
            {
                Assert.Equal(
                    ReportingAuthorityKind.HumanOwner,
                    relationship.AuthorityKind);

                Assert.Null(
                    relationship.SupervisorEmployeeId);
            }
            else
            {
                Assert.Equal(
                    ReportingAuthorityKind.Employee,
                    relationship.AuthorityKind);

                Assert.Equal(
                    "owner-appointed-cto",
                    relationship.SupervisorEmployeeId);
            }
        }
    }

    [Theory]
    [InlineData(EmployeeRole.CTO)]
    [InlineData(EmployeeRole.SRE)]
    [InlineData(EmployeeRole.SoftwareEngineer)]
    [InlineData(EmployeeRole.QAEngineer)]
    public void OnlyCtoCanDelegateToDirectReports(
        EmployeeRole delegatorRole)
    {
        var directory = CreateDirectory();

        var delegator = directory.RequireActive(
            delegatorRole.ToString());

        foreach (var recipient in directory.Employees)
        {
            var expected =
                delegatorRole == EmployeeRole.CTO &&
                recipient.Role != EmployeeRole.CTO;

            var actual =
                EmployeeReportingPolicy.IsDelegationEligible(
                    directory,
                    directory.OrganizationId,
                    delegator.Id,
                    delegator.AgentKey,
                    recipient.Id,
                    recipient.AgentKey);

            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData("wrong-organization")]
    [InlineData("unknown-delegator")]
    [InlineData("wrong-delegator-key")]
    [InlineData("case-delegator-key")]
    [InlineData("unknown-recipient")]
    [InlineData("wrong-recipient-key")]
    [InlineData("case-recipient-key")]
    [InlineData("missing-delegator")]
    [InlineData("missing-recipient")]
    [InlineData("missing-organization")]
    [InlineData("missing-delegator-key")]
    [InlineData("missing-recipient-key")]
    public void InvalidIdentitiesAreDenied(
        string scenario)
    {
        var directory = CreateDirectory();

        string? organizationId =
            directory.OrganizationId;

        string? delegatorId =
            "synthetic-employee-cto";

        string? delegatorKey = "CTO";

        string? recipientId =
            "synthetic-employee-sre";

        string? recipientKey = "SRE";

        switch (scenario)
        {
            case "wrong-organization":
                organizationId = "other-organization";
                break;

            case "unknown-delegator":
                delegatorId = "unknown-employee";
                break;

            case "wrong-delegator-key":
                delegatorKey = "QAEngineer";
                break;

            case "case-delegator-key":
                delegatorKey = "cto";
                break;

            case "unknown-recipient":
                recipientId = "unknown-employee";
                break;

            case "wrong-recipient-key":
                recipientKey = "SoftwareEngineer";
                break;

            case "case-recipient-key":
                recipientKey = "sre";
                break;

            case "missing-delegator":
                delegatorId = null;
                break;

            case "missing-recipient":
                recipientId = null;
                break;

            case "missing-organization":
                organizationId = null;
                break;

            case "missing-delegator-key":
                delegatorKey = null;
                break;

            case "missing-recipient-key":
                recipientKey = null;
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(scenario));
        }

        Assert.False(
            EmployeeReportingPolicy.IsDelegationEligible(
                directory,
                organizationId,
                delegatorId,
                delegatorKey,
                recipientId,
                recipientKey));
    }

    [Theory]
    [InlineData(EmployeeRole.CTO)]
    [InlineData(EmployeeRole.SRE)]
    public void InactiveEmployeesCannotParticipateInDelegation(
        EmployeeRole inactiveRole)
    {
        var original = CreateDirectory();

        var employees = original.Employees
            .Select(e => new Employee(
                e.Id,
                e.Role,
                e.Role != EmployeeRole.CTO && e.IsActive,
                e.ConfiguredCapabilities));

        var directory = new EmployeeDirectory(
            original.OrganizationId,
            employees);

        var relationship =
            EmployeeReportingPolicy.GetRelationship(
                directory,
                directory.OrganizationId,
                "synthetic-employee-sre");

        Assert.NotNull(relationship);

        Assert.Equal(
            "synthetic-employee-cto",
            relationship.SupervisorEmployeeId);

        Assert.False(
            EmployeeReportingPolicy.IsDelegationEligible(
                directory,
                directory.OrganizationId,
                "synthetic-employee-cto",
                "CTO",
                "synthetic-employee-sre",
                "SRE"));
    }

    [Fact]
    public void MissingDirectoryOrUnknownRelationshipIsDenied()
    {
        var directory = CreateDirectory();

        Assert.Null(
            EmployeeReportingPolicy.GetRelationship(
                null,
                directory.OrganizationId,
                "synthetic-employee-cto"));

        Assert.Null(
            EmployeeReportingPolicy.GetRelationship(
                directory,
                "other-organization",
                "synthetic-employee-cto"));

        Assert.Null(
            EmployeeReportingPolicy.GetRelationship(
                directory,
                directory.OrganizationId,
                "unknown-employee"));

        Assert.False(
            EmployeeReportingPolicy.IsDelegationEligible(
                null,
                directory.OrganizationId,
                "synthetic-employee-cto",
                "CTO",
                "synthetic-employee-sre",
                "SRE"));
    }
}