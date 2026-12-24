using Organization.Domain.Resources;

namespace Organization.Application.Runtime;

public sealed record WorkItemSeed(
    string OrganizationId,
    string Objective)
{
    public PilotResourceScope? ResourceScope { get; init; }
}