using System.Collections.Immutable;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Assessment;

public sealed class WorkAssessmentPolicyTests
{
    private static readonly Guid AssignmentId =
        Guid.Parse("ebd3347e-18fa-42db-9798-59a6a0c40b8b");

    private static ImmutableArray<WorkAssignment> Assignments() =>
    [
        new WorkAssignment(
            AssignmentId,
            1,
            "synthetic-cto",
            "synthetic-engineer",
            "SoftwareEngineer",
            "Implement",
            "Synthetic implementation",
            ["build passes", "tests pass"],
            [],
            WorkAssignmentStatus.Completed)
    ];

    private static ImmutableArray<CriterionEvidence> PassingEvidence() =>
    [
        new CriterionEvidence(
            AssignmentId,
            0,
            "build passes",
            CriterionVerificationOutcome.Passed),
        new CriterionEvidence(
            AssignmentId,
            1,
            "tests pass",
            CriterionVerificationOutcome.Passed)
    ];

    [Fact]
    public void CompletePassingEvidenceSatisfiesEveryCriterion()
    {
        var assignments = Assignments();
        var evidence = PassingEvidence();

        var result = WorkAssessmentPolicy.EvaluateCriteria(
            assignments,
            evidence);

        Assert.Equal(WorkAssessmentDisposition.CriteriaSatisfied,
            result.Disposition);
        Assert.Equal("AllAcceptanceCriteriaSatisfied", result.Reason);
        Assert.Equal(2, evidence.Length);
        Assert.Equal(new[] { 0, 1 }, evidence.Select(item => item.CriterionIndex));
        Assert.Equal(new[] { "build passes", "tests pass" },
            evidence.Select(item => item.CriterionText));
        Assert.All(evidence, item =>
        {
            Assert.Equal(AssignmentId, item.AssignmentId);
            Assert.Equal(CriterionVerificationOutcome.Passed, item.Outcome);
        });
    }

    [Fact]
    public void EmptyEvidenceIsBlocked()
    {
        var result = WorkAssessmentPolicy.EvaluateCriteria(
            Assignments(),
            ImmutableArray<CriterionEvidence>.Empty);

        Assert.Equal(WorkAssessmentDisposition.Blocked, result.Disposition);
        Assert.Equal("AcceptanceEvidenceMissing", result.Reason);
    }

    [Fact]
    public void MissingCriterionResultIsBlocked()
    {
        var evidence = PassingEvidence().RemoveAt(1);

        var result = WorkAssessmentPolicy.EvaluateCriteria(
            Assignments(),
            evidence);

        Assert.Equal(WorkAssessmentDisposition.Blocked, result.Disposition);
        Assert.Equal("AcceptanceEvidenceIncomplete", result.Reason);
        Assert.Single(evidence);
        Assert.Equal(0, evidence[0].CriterionIndex);
    }

    [Fact]
    public void ExtraCriterionResultDoesNotSatisfyAcceptance()
    {
        var evidence = PassingEvidence().Add(
            new CriterionEvidence(
                AssignmentId,
                2,
                "unrequested criterion",
                CriterionVerificationOutcome.Passed));

        var result = WorkAssessmentPolicy.EvaluateCriteria(
            Assignments(),
            evidence);

        Assert.Equal(WorkAssessmentDisposition.Blocked, result.Disposition);
        Assert.Equal("AcceptanceEvidenceIncomplete", result.Reason);
        Assert.Equal(3, evidence.Length);
        Assert.Equal(2, evidence[2].CriterionIndex);
    }

    [Fact]
    public void DuplicateCriterionIdentityDoesNotSatisfyAcceptance()
    {
        var evidence = ImmutableArray.Create(
            new CriterionEvidence(
                AssignmentId,
                0,
                "build passes",
                CriterionVerificationOutcome.Passed),
            new CriterionEvidence(
                AssignmentId,
                0,
                "build passes",
                CriterionVerificationOutcome.Passed));

        var result = WorkAssessmentPolicy.EvaluateCriteria(
            Assignments(),
            evidence);

        Assert.Equal(WorkAssessmentDisposition.Rejected, result.Disposition);
        Assert.Equal("AcceptanceCriterionMismatch", result.Reason);
        Assert.Equal(2, evidence.Length);
        Assert.Equal(evidence[0].AssignmentId, evidence[1].AssignmentId);
        Assert.Equal(evidence[0].CriterionIndex, evidence[1].CriterionIndex);
    }

    [Theory]
    [InlineData("assignment")]
    [InlineData("index")]
    [InlineData("text")]
    public void IncorrectCriterionBindingIsRejected(string mismatch)
    {
        var evidence = PassingEvidence();
        var incorrect = mismatch switch
        {
            "assignment" => evidence.SetItem(
                0,
                evidence[0] with
                {
                    AssignmentId = Guid.Parse("00000000-0000-0000-0000-000000000999")
                }),
            "index" => evidence.SetItem(
                0,
                evidence[0] with { CriterionIndex = 7 }),
            "text" => evidence.SetItem(
                0,
                evidence[0] with { CriterionText = "different criterion" }),
            _ => throw new ArgumentOutOfRangeException(nameof(mismatch))
        };

        var result = WorkAssessmentPolicy.EvaluateCriteria(
            Assignments(),
            incorrect);

        Assert.Equal(WorkAssessmentDisposition.Rejected, result.Disposition);
        Assert.Equal("AcceptanceCriterionMismatch", result.Reason);
        Assert.Equal(2, incorrect.Length);
        Assert.Equal(CriterionVerificationOutcome.Passed, incorrect[1].Outcome);
    }

    [Fact]
    public void FailedCriterionIsRejected()
    {
        var evidence = PassingEvidence().SetItem(
            1,
            PassingEvidence()[1] with
            {
                Outcome = CriterionVerificationOutcome.Failed
            });

        var result = WorkAssessmentPolicy.EvaluateCriteria(
            Assignments(),
            evidence);

        Assert.Equal(WorkAssessmentDisposition.Rejected, result.Disposition);
        Assert.Equal("AcceptanceCriterionFailed", result.Reason);
        Assert.Equal(CriterionVerificationOutcome.Failed, evidence[1].Outcome);
    }

    [Theory]
    [InlineData(CriterionVerificationOutcome.Unverified)]
    [InlineData((CriterionVerificationOutcome)99)]
    public void UnverifiedOrUndefinedOutcomeIsBlocked(
        CriterionVerificationOutcome outcome)
    {
        var evidence = PassingEvidence().SetItem(
            1,
            PassingEvidence()[1] with { Outcome = outcome });

        var result = WorkAssessmentPolicy.EvaluateCriteria(
            Assignments(),
            evidence);

        Assert.Equal(WorkAssessmentDisposition.Blocked, result.Disposition);
        Assert.Equal("AcceptanceCriterionUnverified", result.Reason);
        Assert.Equal(outcome, evidence[1].Outcome);
    }
}
