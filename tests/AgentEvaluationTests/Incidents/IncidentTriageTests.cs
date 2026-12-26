using System.Collections.Immutable;
using Organization.Domain.Employees;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Incidents;

public sealed class IncidentTriageTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string WebsiteId = "site-pilot";

    private static readonly Guid IncidentId =
        Guid.Parse("b8a4d3ed-5f3f-4f0e-a4df-f6a0ab80f2f5");

    private static readonly Guid ObservationId =
        Guid.Parse("4fa5a0ec-3bb1-4e82-8f3f-8cb7f405d4d8");

    private static readonly DateTimeOffset ObservedAtUtc =
        new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private static PilotResourceScope ApprovedScope => new(
        OrganizationId,
        WebsiteId,
        "repo-pilot",
        "0123456789abcdef0123456789abcdef01234567",
        "engineering-workspace",
        "qa-workspace");

    public static TheoryData<
        WebsiteObservationOutcome,
        IncidentEvidenceClassification,
        IncidentSeverity,
        EmployeeRole[]> ClassificationCases => new()
    {
        {
            WebsiteObservationOutcome.Healthy,
            IncidentEvidenceClassification.ObservedCondition,
            IncidentSeverity.Unclassified,
            []
        },
        {
            WebsiteObservationOutcome.Degraded,
            IncidentEvidenceClassification.ObservedCondition,
            IncidentSeverity.Medium,
            [EmployeeRole.SRE]
        },
        {
            WebsiteObservationOutcome.Unavailable,
            IncidentEvidenceClassification.ObservedCondition,
            IncidentSeverity.High,
            [EmployeeRole.SRE]
        },
        {
            WebsiteObservationOutcome.Inconclusive,
            IncidentEvidenceClassification.Inconclusive,
            IncidentSeverity.Unclassified,
            [EmployeeRole.SRE]
        }
    };

    [Theory]
    [MemberData(nameof(ClassificationCases))]
    public void CTOTEST_CLASSIFICATION_CasesReturnDeterministicTriage(
        WebsiteObservationOutcome outcome,
        IncidentEvidenceClassification expectedEvidence,
        IncidentSeverity expectedSeverity,
        EmployeeRole[] expectedRoles)
    {
        var observation = CreateObservation(outcome);

        var result = IncidentTriagePolicy.Evaluate(observation, ApprovedScope);

        Assert.Same(observation, result.Observation);
        Assert.Equal(expectedEvidence, result.EvidenceClassification);
        Assert.Equal(expectedSeverity, result.Severity);
        Assert.Equal(expectedRoles, result.RequiredRoles.ToArray());
        Assert.Equal("CTO-003-v1", result.PolicyVersion);

        Assert.Equal(IncidentId, result.Observation.IncidentId);
        Assert.Equal(ObservationId, result.Observation.ObservationId);
        Assert.Equal(OrganizationId, result.Observation.OrganizationId);
        Assert.Equal(WebsiteId, result.Observation.WebsiteId);
        Assert.Equal(ObservedAtUtc, result.Observation.ObservedAtUtc);
        Assert.Equal(outcome, result.Observation.Outcome);
    }

    [Fact]
    public void CTOTEST_HEALTHY_DoesNotRecommendSpecialistRolesOrOperatorExpansion()
    {
        var observation = CreateObservation(WebsiteObservationOutcome.Healthy);

        var result = IncidentTriagePolicy.Evaluate(observation, ApprovedScope);

        Assert.Equal(IncidentEvidenceClassification.ObservedCondition, result.EvidenceClassification);
        Assert.Equal(IncidentSeverity.Unclassified, result.Severity);
        Assert.Empty(result.RequiredRoles);
        Assert.DoesNotContain(EmployeeRole.CTO, result.RequiredRoles);
        Assert.DoesNotContain(EmployeeRole.SoftwareEngineer, result.RequiredRoles);
        Assert.DoesNotContain(EmployeeRole.QAEngineer, result.RequiredRoles);
    }

    [Theory]
    [InlineData(WebsiteObservationOutcome.Degraded)]
    [InlineData(WebsiteObservationOutcome.Unavailable)]
    [InlineData(WebsiteObservationOutcome.Inconclusive)]
    public void CTOTEST_NON_HEALTHY_DoesNotRecommendCTOEngineerOrQAAssignments(
        WebsiteObservationOutcome outcome)
    {
        var result = IncidentTriagePolicy.Evaluate(CreateObservation(outcome), ApprovedScope);

        Assert.DoesNotContain(EmployeeRole.CTO, result.RequiredRoles);
        Assert.DoesNotContain(EmployeeRole.SoftwareEngineer, result.RequiredRoles);
        Assert.DoesNotContain(EmployeeRole.QAEngineer, result.RequiredRoles);
    }

    [Fact]
    public void CTOTEST_CORRELATION_IdenticalInputProducesEquivalentTriage()
    {
        var observation = CreateObservation(
            WebsiteObservationOutcome.Degraded);

        var first = IncidentTriagePolicy.Evaluate(
            observation,
            ApprovedScope);

        var second = IncidentTriagePolicy.Evaluate(
            observation,
            ApprovedScope);

        Assert.Equal(first.Observation, second.Observation);

        Assert.Equal(
            first.EvidenceClassification,
            second.EvidenceClassification);

        Assert.Equal(first.Severity, second.Severity);

        Assert.Equal(
            first.RequiredRoles.ToArray(),
            second.RequiredRoles.ToArray());

        Assert.Equal(first.PolicyVersion, second.PolicyVersion);

        Assert.Equal(
            IncidentTriagePolicy.Version,
            first.PolicyVersion);
    }

    [Fact]
    public void CTOTEST_HEALTHY_IsNotRemediationAcceptanceOrClosure()
    {
        var result = IncidentTriagePolicy.Evaluate(
            CreateObservation(WebsiteObservationOutcome.Healthy),
            ApprovedScope);

        Assert.Equal(IncidentEvidenceClassification.ObservedCondition, result.EvidenceClassification);
        Assert.Equal(IncidentSeverity.Unclassified, result.Severity);
        Assert.Equal(WebsiteObservationOutcome.Healthy, result.Observation.Outcome);
        Assert.Empty(result.RequiredRoles);
    }

    [Fact]
    public void CTOTEST_NULL_ObservationIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() =>
            IncidentTriagePolicy.Evaluate(null!, ApprovedScope));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CTOTEST_EMPTY_IdentityIsRejected(bool emptyIncidentId)
    {
        var observation = CreateObservation(WebsiteObservationOutcome.Healthy) with
        {
            IncidentId = emptyIncidentId ? Guid.Empty : IncidentId,
            ObservationId = emptyIncidentId ? ObservationId : Guid.Empty
        };

        Assert.Throws<ArgumentException>(() =>
            IncidentTriagePolicy.Evaluate(observation, ApprovedScope));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CTOTEST_TIMESTAMP_MustBeNonDefaultUtc(bool defaultTimestamp)
    {
        var observation = CreateObservation(WebsiteObservationOutcome.Healthy) with
        {
            ObservedAtUtc = defaultTimestamp
                ? default
                : new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.FromHours(1))
        };

        Assert.Throws<ArgumentException>(() =>
            IncidentTriagePolicy.Evaluate(observation, ApprovedScope));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CTOTEST_RESOURCE_MismatchIsRejected(bool organizationMismatch)
    {
        var observation = CreateObservation(WebsiteObservationOutcome.Healthy) with
        {
            OrganizationId = organizationMismatch ? "other-organization" : OrganizationId,
            WebsiteId = organizationMismatch ? WebsiteId : "other-site"
        };

        Assert.Throws<InvalidOperationException>(() =>
            IncidentTriagePolicy.Evaluate(observation, ApprovedScope));
    }

    [Fact]
    public void CTOTEST_UNKNOWN_OutcomeIsRejected()
    {
        var observation = CreateObservation(WebsiteObservationOutcome.Healthy) with
        {
            Outcome = (WebsiteObservationOutcome)int.MaxValue
        };

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            IncidentTriagePolicy.Evaluate(observation, ApprovedScope));
    }

    [Fact]
    public void CTOTEST_NULL_ApprovedScopeIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() =>
            IncidentTriagePolicy.Evaluate(CreateObservation(WebsiteObservationOutcome.Healthy), null!));
    }

    private static IncidentObservation CreateObservation(WebsiteObservationOutcome outcome) =>
        new(
            IncidentId,
            ObservationId,
            OrganizationId,
            WebsiteId,
            ObservedAtUtc,
            outcome);
}
