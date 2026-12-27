using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class EngineeringCandidatePolicyTests
{
    private const string Source = "class SyntheticSource { const string Marker = \"old\"; }\n";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    private static PilotResourceScope CreateScope() => new(
        "synthetic-organization",
        "synthetic-site",
        "synthetic-repository",
        Revision,
        "synthetic-engineering-workspace",
        "synthetic-qa-workspace");

    private static ApprovedEngineeringFile CreateFile(
        string? content = null,
        PilotResourceScope? scope = null,
        string path = "src/SyntheticSource.cs")
    {
        var approvedContent = content ?? Source;
        return new ApprovedEngineeringFile(
            scope ?? CreateScope(),
            path,
            approvedContent,
            IndependentHash(approvedContent));
    }

    private static string IndependentHash(string content) =>
        Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(content)))
            .ToLowerInvariant();

    [Fact]
    public void ApprovedFileBindsSyntheticSnapshotToItsContentDigest()
    {
        var scope = CreateScope();
        var file = CreateFile(scope: scope);

        Assert.Same(scope, file.Scope);
        Assert.Equal("src/SyntheticSource.cs", file.RelativePath);
        Assert.Equal(Source, file.Content);
        Assert.Equal(IndependentHash(Source), file.ContentSha256);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../outside.cs")]
    [InlineData("./hidden.cs")]
    [InlineData("src//file.cs")]
    [InlineData("/absolute.cs")]
    [InlineData("src\\file.cs")]
    [InlineData(".git/config")]
    [InlineData("src/.hidden.cs")]
    [InlineData("src/name:stream.cs")]
    public void ApprovedFileRejectsInvalidRelativePaths(string path)
    {
        Assert.Throws<ArgumentException>(() => CreateFile(path: path));
    }

    [Fact]
    public void ApprovedFileRejectsMalformedAndOversizedUtf8Text()
    {
        Assert.Throws<ArgumentException>(() => CreateFile(content: "contains\0nul"));
        Assert.Throws<ArgumentException>(() => CreateFile(content: new string('\uD800', 1)));
        Assert.Throws<ArgumentException>(() => CreateFile(
            content: new string('x', ApprovedEngineeringFile.MaximumFileBytes + 1)));

        var oversizedUtf8 = new string('é', ApprovedEngineeringFile.MaximumFileBytes / 2 + 1);
        Assert.True(oversizedUtf8.Length < ApprovedEngineeringFile.MaximumFileBytes);
        Assert.Throws<ArgumentException>(() => CreateFile(content: oversizedUtf8));
    }

    [Fact]
    public void ApprovedFileRejectsMismatchedBaseContentDigest()
    {
        Assert.Throws<InvalidOperationException>(() => new ApprovedEngineeringFile(
            CreateScope(),
            "src/SyntheticSource.cs",
            Source,
            new string('0', 64)));
    }

    [Fact]
    public void ExactReplacementBindsIdentityScopeContentAndIndependentEvidenceDigests()
    {
        var scope = CreateScope();
        var file = CreateFile(scope: scope);
        var invocationId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var executionId = Guid.Parse("20000000-0000-0000-0000-000000000002");
        var assignmentId = Guid.Parse("30000000-0000-0000-0000-000000000003");
        const string employeeId = "synthetic-employee-software";

        var candidate = EngineeringCandidatePolicy.Create(
            file,
            new EngineeringReplacement(file.ContentSha256, "old", "new"),
            invocationId,
            executionId,
            assignmentId,
            employeeId);

        Assert.Equal(Source, file.Content);
        Assert.Equal(invocationId, candidate.Data.InvocationId);
        Assert.Equal(executionId, candidate.Data.ExecutionId);
        Assert.Equal(assignmentId, candidate.Data.AssignmentId);
        Assert.Equal(scope.OrganizationId, candidate.Data.OrganizationId);
        Assert.Equal(employeeId, candidate.Data.EmployeeId);
        Assert.Equal(scope.RepositoryId, candidate.Data.RepositoryId);
        Assert.Equal(scope.EngineerWorkspaceId, candidate.Data.WorkspaceId);
        Assert.Equal(scope.RepositoryRevision, candidate.Data.BaseRevision);
        Assert.Equal(file.RelativePath, candidate.Data.RelativePath);
        Assert.Equal(IndependentHash(Source), candidate.Data.BeforeSha256);
        Assert.Equal(IndependentHash(Source.Replace("old", "new", StringComparison.Ordinal)), candidate.Data.AfterSha256);
        Assert.Equal(Source.IndexOf("old", StringComparison.Ordinal), candidate.Data.ReplacementOffset);
        Assert.Equal("old", candidate.Data.RemovedText);
        Assert.Equal("new", candidate.Data.InsertedText);
        Assert.Equal(Source.Replace("old", "new", StringComparison.Ordinal), candidate.Data.CandidateContent);

        var independentEvidenceDigest = Convert.ToHexString(
            SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(candidate.Data)))
            .ToLowerInvariant();
        Assert.Equal(independentEvidenceDigest, candidate.EvidenceSha256);
        Assert.Equal(Source, file.Content);
    }

    [Theory]
    [InlineData("prefix without token", "missing")]
    [InlineData("token and token", "token")]
    [InlineData("aaaa", "aaa")]
    public void ReplacementMustMatchExactlyOnceWithoutOverlap(
        string content,
        string oldText)
    {
        var file = CreateFile(content: content);

        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file,
            new EngineeringReplacement(file.ContentSha256, oldText, "replacement"),
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            Guid.Parse("20000000-0000-0000-0000-000000000002"),
            Guid.Parse("30000000-0000-0000-0000-000000000003"),
            "synthetic-employee-software"));
    }

    [Fact]
    public void ReplacementRejectsUnchangedEmptyAndOversizedReplacementText()
    {
        var file = CreateFile();
        var invocationId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var executionId = Guid.Parse("20000000-0000-0000-0000-000000000002");
        var assignmentId = Guid.Parse("30000000-0000-0000-0000-000000000003");

        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file,
            new EngineeringReplacement(file.ContentSha256, "old", "old"),
            invocationId,
            executionId,
            assignmentId,
            "synthetic-employee-software"));
        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file,
            new EngineeringReplacement(file.ContentSha256, "", "new"),
            invocationId,
            executionId,
            assignmentId,
            "synthetic-employee-software"));
        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file,
            new EngineeringReplacement(
                file.ContentSha256,
                "old",
                new string('x', 16_385)),
            invocationId,
            executionId,
            assignmentId,
            "synthetic-employee-software"));
    }

    [Fact]
    public void CandidateRejectsMismatchedBaseDigestAndOversizedResult()
    {
        var file = CreateFile();
        var ids = new[]
        {
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            Guid.Parse("20000000-0000-0000-0000-000000000002"),
            Guid.Parse("30000000-0000-0000-0000-000000000003")
        };

        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file,
            new EngineeringReplacement(new string('0', 64), "old", "new"),
            ids[0], ids[1], ids[2], "synthetic-employee-software"));

        var maximum = new string('x', ApprovedEngineeringFile.MaximumFileBytes - 1) + "z";
        var maximumFile = CreateFile(content: maximum);
        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            maximumFile,
            new EngineeringReplacement(maximumFile.ContentSha256, "z", "zz"),
            ids[0], ids[1], ids[2], "synthetic-employee-software"));
    }

    [Fact]
    public void ValidDeletionUsesEmptyInsertionAndRetainsOriginalSnapshot()
    {
        var file = CreateFile();
        var candidate = EngineeringCandidatePolicy.Create(
            file,
            new EngineeringReplacement(file.ContentSha256, "old", ""),
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            Guid.Parse("20000000-0000-0000-0000-000000000002"),
            Guid.Parse("30000000-0000-0000-0000-000000000003"),
            "synthetic-employee-software");

        Assert.Equal("old", candidate.Data.RemovedText);
        Assert.Equal(string.Empty, candidate.Data.InsertedText);
        Assert.Equal(Source.Replace("old", "", StringComparison.Ordinal), candidate.Data.CandidateContent);
        Assert.Equal(IndependentHash(candidate.Data.CandidateContent), candidate.Data.AfterSha256);
        Assert.Equal(Source, file.Content);
    }

    [Fact]
    public void CandidateRejectsIncompleteIdentity()
    {
        var file = CreateFile();
        var executionId = Guid.Parse("20000000-0000-0000-0000-000000000002");
        var assignmentId = Guid.Parse("30000000-0000-0000-0000-000000000003");
        var replacement = new EngineeringReplacement(file.ContentSha256, "old", "new");

        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file, replacement, Guid.Empty, executionId, assignmentId, "synthetic-employee-software"));
        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file, replacement, Guid.Parse("10000000-0000-0000-0000-000000000001"), Guid.Empty, assignmentId, "synthetic-employee-software"));
        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file, replacement, Guid.Parse("10000000-0000-0000-0000-000000000001"), executionId, Guid.Empty, "synthetic-employee-software"));
        Assert.Throws<InvalidOperationException>(() => EngineeringCandidatePolicy.Create(
            file, replacement, Guid.Parse("10000000-0000-0000-0000-000000000001"), executionId, assignmentId, " "));
    }
}
