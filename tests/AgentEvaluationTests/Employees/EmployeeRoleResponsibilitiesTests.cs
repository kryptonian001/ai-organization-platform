using Organization.Domain.Employees;

namespace AgentEvaluationTests.Employees;

public sealed class EmployeeRoleResponsibilitiesTests
{
    [Fact]
    public void CtoHasExpectedResponsibilities()
    {
        AssertResponsibilities(
            EmployeeRole.CTO,
            EmployeeResponsibility.TechnicalOversight,
            EmployeeResponsibility.WorkPlanning,
            EmployeeResponsibility.WorkAssignment,
            EmployeeResponsibility.ReleaseReadinessReview);
    }

    [Fact]
    public void SreHasExpectedResponsibilities()
    {
        AssertResponsibilities(
            EmployeeRole.SRE,
            EmployeeResponsibility.WebsiteMonitoring,
            EmployeeResponsibility.IncidentDetection,
            EmployeeResponsibility.IncidentInvestigation,
            EmployeeResponsibility.IncidentReporting);
    }

    [Fact]
    public void SoftwareEngineerHasExpectedResponsibilities()
    {
        AssertResponsibilities(
            EmployeeRole.SoftwareEngineer,
            EmployeeResponsibility.RemediationPlanning,
            EmployeeResponsibility.IsolatedRemediation);
    }

    [Fact]
    public void QaEngineerHasExpectedResponsibilities()
    {
        AssertResponsibilities(
            EmployeeRole.QAEngineer,
            EmployeeResponsibility.TestPlanning,
            EmployeeResponsibility.IndependentValidation,
            EmployeeResponsibility.ValidationEvidence);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    public void UnsupportedRolesAreRejected(int role)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => EmployeeRoleResponsibilities.Get(
                (EmployeeRole)role));
    }

    [Fact]
    public void RemediationAndIndependentValidationAreSeparate()
    {
        var roles = Enum.GetValues<EmployeeRole>();

        var remediationRoles = roles.Where(role =>
            EmployeeRoleResponsibilities.Get(role)
                .Contains(EmployeeResponsibility.IsolatedRemediation));

        var validationRoles = roles.Where(role =>
            EmployeeRoleResponsibilities.Get(role)
                .Contains(EmployeeResponsibility.IndependentValidation));

        Assert.Equal(
            EmployeeRole.SoftwareEngineer,
            Assert.Single(remediationRoles));

        Assert.Equal(
            EmployeeRole.QAEngineer,
            Assert.Single(validationRoles));
    }

    [Fact]
    public void HumanReleaseApprovalIsRequired()
    {
        Assert.True(
            EmployeeRoleResponsibilities.HumanReleaseApprovalRequired);
    }

    private static void AssertResponsibilities(
        EmployeeRole role,
        params EmployeeResponsibility[] expected)
    {
        var actual = EmployeeRoleResponsibilities.Get(role);

        Assert.Equal(expected, actual.ToArray());
    }
}