namespace Organization.Contracts.Models;

public sealed record CtoAssessment(
    string OrganizationName,
    string ExecutiveSummary,
    string[] IdentifiedRisks,
    DevelopmentPriority[] Priorities,
    bool RequiresHumanApproval
);
