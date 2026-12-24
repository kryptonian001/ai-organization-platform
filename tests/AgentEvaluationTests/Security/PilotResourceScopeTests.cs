using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;

namespace AgentEvaluationTests.Security;

public sealed class PilotResourceScopeTests
{
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    public static TheoryData<string?> InvalidIdentifiers => new()
    {
        { (string?)null }, "", " ", "\t", new string('a', 65), "Uppercase", "https://example.invalid",
        "c:\\workspace", "../secret", "a/b", "a%2fb", "a%5cb", "id;drop-table",
        "id' OR '1'='1", "id\nother"
    };

    [Theory]
    [MemberData(nameof(InvalidIdentifiers))]
    public void ResourceIdentifiersMustBeCanonical(string? invalid)
    {
        for (var index = 0; index < 4; index++)
        {
            var ids = new[] { "site", "repo", "engineering", "qa" };
            ids[index] = invalid!;
            Assert.Throws<ArgumentException>(() => new PilotResourceScope(
                "org", ids[0], ids[1], Revision, ids[2], ids[3]));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void OrganizationIdentityIsRequired(string? organization) =>
        Assert.ThrowsAny<ArgumentException>(() => new PilotResourceScope(
            organization!, "site", "repo", Revision, "engineering", "qa"));

    [Fact]
    public void MaximumLengthCanonicalResourceIdentifiersAreAccepted()
    {
        var identifier = new string('a', 64);
        var scope = new PilotResourceScope("org", identifier, identifier, Revision, identifier, "qa");
        Assert.Equal(identifier, scope.WebsiteId);
        Assert.Equal(identifier, scope.RepositoryId);
        Assert.Equal(identifier, scope.EngineerWorkspaceId);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(64)]
    public void CanonicalRevisionIsAccepted(int length)
    {
        var revision = new string('a', length);
        Assert.Equal(revision, new PilotResourceScope(
            "org", "site", "repo", revision, "engineering", "qa").RepositoryRevision);
    }

    public static TheoryData<string?> InvalidRevisions => new()
    {
        { (string?)null }, "", "main", "HEAD", "01234567", new string('a', 39),
        new string('a', 41), new string('a', 63), new string('a', 65),
        new string('A', 40), new string('a', 39) + "g", new string('f', 63) + "F"
    };

    [Theory]
    [MemberData(nameof(InvalidRevisions))]
    public void NoncanonicalRevisionIsRejected(string? revision) =>
        Assert.Throws<ArgumentException>(() => new PilotResourceScope(
            "org", "site", "repo", revision!, "engineering", "qa"));

    [Fact]
    public void WorkspaceIdentitiesMustDiffer() =>
        Assert.Throws<ArgumentException>(() => new PilotResourceScope(
            "org", "site", "repo", Revision, "workspace", "workspace"));

    [Fact]
    public void ScopeIsBoundToWorkItemOrganization() =>
        Assert.Throws<InvalidOperationException>(() => WorkItem.Create(
            Guid.NewGuid(), "other", "objective", Scope()));

    [Theory]
    [InlineData(ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted)]
    [InlineData(ExecutionLifecycleStatus.Failed, ExecutionLifecycleReason.ExecutionException)]
    [InlineData(ExecutionLifecycleStatus.Cancelled, ExecutionLifecycleReason.Cancellation)]
    [InlineData(ExecutionLifecycleStatus.AwaitingHuman, ExecutionLifecycleReason.HumanReviewRequired)]
    public void LifecycleStorePreservesAdmittedScope(
        ExecutionLifecycleStatus status, ExecutionLifecycleReason reason)
    {
        var scope = Scope();
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var execution = Guid.NewGuid();
        var assignment = Guid.NewGuid();
        store.Start(execution, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed("org", "objective") { ResourceScope = scope },
            new AdvisoryExecutionOrigin("operator", AdvisoryExecutionPurpose.Delegation));
        Assert.Same(scope, store.GetWorkItem(execution)!.Work.ResourceScope);
        store.RecordPlan(execution, [new WorkAssignment(assignment, 1, "cto", "employee", "SRE",
            "title", "objective", ["criterion"], [], WorkAssignmentStatus.Planned)]);
        Assert.Same(scope, store.GetWorkItem(execution)!.Work.ResourceScope);
        store.StartAssignment(execution, assignment);
        Assert.Same(scope, store.GetWorkItem(execution)!.Work.ResourceScope);
        if (status == ExecutionLifecycleStatus.Completed)
        {
            store.FinishAssignment(execution, assignment, WorkAssignmentStatus.Completed);
            Assert.Same(scope, store.GetWorkItem(execution)!.Work.ResourceScope);
        }
        store.Transition(execution, status, reason);
        Assert.Same(scope, store.GetWorkItem(execution)!.Work.ResourceScope);
        Assert.Equal(new PilotResourceScope("org", "site", "repo", Revision, "engineering", "qa"), scope);
    }

    private static PilotResourceScope Scope() =>
        new("org", "site", "repo", Revision, "engineering", "qa");
}
