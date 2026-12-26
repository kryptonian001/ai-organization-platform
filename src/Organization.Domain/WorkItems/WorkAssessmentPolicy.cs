using System.Collections.Immutable;

namespace Organization.Domain.WorkItems;

public static class WorkAssessmentPolicy
{
    public static (
        WorkAssessmentDisposition Disposition,
        string Reason) EvaluateCriteria(
            ImmutableArray<WorkAssignment> assignments,
            ImmutableArray<CriterionEvidence> evidence)
    {
        if (assignments.IsDefaultOrEmpty ||
            evidence.IsDefaultOrEmpty)
        {
            return (
                WorkAssessmentDisposition.Blocked,
                "AcceptanceEvidenceMissing");
        }

        var expectedCount = assignments.Sum(
            assignment => assignment.AcceptanceCriteria.Length);

        if (expectedCount == 0 ||
            evidence.Length != expectedCount ||
            evidence.Any(item => item is null))
        {
            return (
                WorkAssessmentDisposition.Blocked,
                "AcceptanceEvidenceIncomplete");
        }

        foreach (var assignment in assignments)
        {
            for (var index = 0;
                 index < assignment.AcceptanceCriteria.Length;
                 index++)
            {
                var matches = evidence
                    .Where(item =>
                        item.AssignmentId == assignment.AssignmentId &&
                        item.CriterionIndex == index)
                    .ToArray();

                if (matches.Length != 1 ||
                    !StringComparer.Ordinal.Equals(
                        matches[0].CriterionText,
                        assignment.AcceptanceCriteria[index]))
                {
                    return (
                        WorkAssessmentDisposition.Rejected,
                        "AcceptanceCriterionMismatch");
                }

                if (matches[0].Outcome ==
                    CriterionVerificationOutcome.Failed)
                {
                    return (
                        WorkAssessmentDisposition.Rejected,
                        "AcceptanceCriterionFailed");
                }

                if (matches[0].Outcome !=
                    CriterionVerificationOutcome.Passed)
                {
                    return (
                        WorkAssessmentDisposition.Blocked,
                        "AcceptanceCriterionUnverified");
                }
            }
        }

        return (
            WorkAssessmentDisposition.CriteriaSatisfied,
            "AllAcceptanceCriteriaSatisfied");
    }
}