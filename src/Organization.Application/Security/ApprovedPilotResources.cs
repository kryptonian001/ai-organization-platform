using Organization.Domain.Resources;

namespace Organization.Application.Security;

public sealed record ApprovedPilotResources(
    PilotResourceScope? Scope);