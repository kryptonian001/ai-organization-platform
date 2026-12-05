namespace Organization.Contracts.Models;

public sealed record DevelopmentPriority(
    int Rank,
    string Title,
    string Description,
    string Rationale,
    string ExpectedOutcome
);