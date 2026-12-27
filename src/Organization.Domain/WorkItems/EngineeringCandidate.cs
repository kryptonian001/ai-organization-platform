using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Organization.Domain.Resources;

namespace Organization.Domain.WorkItems;

public sealed class ApprovedEngineeringFile
{
    public const int MaximumFileBytes = 65_536;

    public PilotResourceScope Scope { get; }
    public string RelativePath { get; }
    public string Content { get; }
    public string ContentSha256 { get; }

    public ApprovedEngineeringFile(
        PilotResourceScope scope,
        string relativePath,
        string content,
        string expectedSha256)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (string.IsNullOrWhiteSpace(relativePath) ||
            relativePath.Length > 240 ||
            relativePath.Split('/').Any(segment =>
                string.IsNullOrEmpty(segment) ||
                segment.StartsWith('.') ||
                segment.Any(c =>
                    !(char.IsAsciiLetterOrDigit(c) ||
                      c is '_' or '-' or '.'))))
        {
            throw new ArgumentException(
                "Invalid approved source-file path.");
        }

        if (!EngineeringCandidatePolicy.IsBoundedText(
                content, MaximumFileBytes))
        {
            throw new ArgumentException(
                "Invalid approved source content.");
        }

        var digest =
            EngineeringCandidatePolicy.HashText(content);

        if (!StringComparer.Ordinal.Equals(
                digest, expectedSha256))
        {
            throw new InvalidOperationException(
                "Approved source content digest mismatch.");
        }

        Scope = scope;
        RelativePath = relativePath;
        Content = content;
        ContentSha256 = digest;
    }
}

public sealed record EngineeringFileView(
    string RepositoryId,
    string BaseRevision,
    string RelativePath,
    string Content,
    string ContentSha256);

public sealed record EngineeringReplacement(
    string ExpectedBaseSha256,
    string OldText,
    string NewText);

public sealed record EngineeringCandidateData(
    Guid InvocationId,
    Guid ExecutionId,
    Guid AssignmentId,
    string OrganizationId,
    string EmployeeId,
    string RepositoryId,
    string WorkspaceId,
    string BaseRevision,
    string RelativePath,
    string BeforeSha256,
    string AfterSha256,
    int ReplacementOffset,
    string RemovedText,
    string InsertedText,
    string CandidateContent);

public sealed record EngineeringCandidate(
    EngineeringCandidateData Data,
    string EvidenceSha256);

public static class EngineeringCandidatePolicy
{
    private static readonly UTF8Encoding Utf8 =
        new(false, true);

    public static string HashText(string content) =>
        HashBytes(Utf8.GetBytes(content));

    private static string HashBytes(byte[] content) =>
        Convert.ToHexString(
            SHA256.HashData(content))
            .ToLowerInvariant();

    internal static bool IsBoundedText(
        string? content,
        int maximumBytes)
    {
        if (content is null ||
            content.Length > maximumBytes ||
            content.Contains('\0'))
        {
            return false;
        }

        try
        {
            return Utf8.GetByteCount(content)
                <= maximumBytes;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    public static EngineeringCandidate Create(
        ApprovedEngineeringFile file,
        EngineeringReplacement replacement,
        Guid invocationId,
        Guid executionId,
        Guid assignmentId,
        string employeeId)
    {
        if (invocationId == Guid.Empty ||
            executionId == Guid.Empty ||
            assignmentId == Guid.Empty ||
            string.IsNullOrWhiteSpace(employeeId))
        {
            throw new InvalidOperationException(
                "Candidate identity is incomplete.");
        }

        if (!StringComparer.Ordinal.Equals(
                file.ContentSha256,
                replacement.ExpectedBaseSha256) ||
            string.IsNullOrEmpty(replacement.OldText) ||
            !IsBoundedText(replacement.OldText, 16_384) ||
            !IsBoundedText(replacement.NewText, 16_384) ||
            replacement.OldText == replacement.NewText)
        {
            throw new InvalidOperationException(
                "Invalid remediation replacement.");
        }

        var offset = file.Content.IndexOf(
            replacement.OldText,
            StringComparison.Ordinal);

        if (offset < 0 ||
            file.Content.IndexOf(
                replacement.OldText,
                offset + 1,
                StringComparison.Ordinal) >= 0)
        {
            throw new InvalidOperationException(
                "Replacement must match exactly once.");
        }

        var candidateContent =
            file.Content[..offset] +
            replacement.NewText +
            file.Content[
                (offset + replacement.OldText.Length)..];

        if (!IsBoundedText(
                candidateContent,
                ApprovedEngineeringFile.MaximumFileBytes))
        {
            throw new InvalidOperationException(
                "Candidate exceeds the permitted size.");
        }

        var data = new EngineeringCandidateData(
            invocationId,
            executionId,
            assignmentId,
            file.Scope.OrganizationId,
            employeeId,
            file.Scope.RepositoryId,
            file.Scope.EngineerWorkspaceId,
            file.Scope.RepositoryRevision,
            file.RelativePath,
            file.ContentSha256,
            HashText(candidateContent),
            offset,
            replacement.OldText,
            replacement.NewText,
            candidateContent);

        var evidenceSha256 = HashBytes(
            JsonSerializer.SerializeToUtf8Bytes(data));

        return new EngineeringCandidate(
            data,
            evidenceSha256);
    }
}