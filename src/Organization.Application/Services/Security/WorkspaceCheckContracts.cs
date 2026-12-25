using System.Collections.Immutable;
using Organization.Contracts.Runtime;

namespace Organization.Application.Security;

public enum WorkspaceCheckOperation
{
    BuildImplementation = 1,
    TestImplementation,
    RunIndependentValidation
}

public sealed record WorkspaceCheckRequest(
    WorkspaceCheckOperation Operation,
    string WorkspaceId,
    string Revision);

public sealed class WorkspaceCheckPlan
{
    internal WorkspaceCheckPlan(
        Guid invocationId,
        EmployeeExecutionSnapshot employee,
        WorkspaceCheckRequest request)
    {
        if (!Enum.IsDefined(request.Operation))
        {
            throw new ArgumentOutOfRangeException(
                nameof(request));
        }

        InvocationId = invocationId;
        Employee = employee;
        Request = request;
    }

    public Guid InvocationId { get; }

    public EmployeeExecutionSnapshot Employee { get; }

    public WorkspaceCheckRequest Request { get; }

    public string Executable => "dotnet";

    public ImmutableArray<string> Arguments =>
        Request.Operation switch
        {
            WorkspaceCheckOperation.BuildImplementation =>
                ["build", "--no-restore"],

            WorkspaceCheckOperation.TestImplementation =>
                ["test", "--no-restore"],

            WorkspaceCheckOperation.RunIndependentValidation =>
                ["test", "--no-restore"],

            _ => throw new InvalidOperationException(
                "Unsupported workspace operation.")
        };

    public TimeSpan Timeout =>
        TimeSpan.FromMinutes(2);

    public bool RequiresDisposableEnvironment => true;

    public bool RequiresReadOnlySource => true;

    public bool RequiresIsolatedWritableScratch => true;

    public bool RequiresNonRootUser => true;

    public bool RequiresBoundedResources => true;

    public bool AllowsShell => false;

    public bool AllowsExternalNetwork => false;

    public bool AllowsHostMounts => false;

    public bool AllowsProductionCredentials => false;

    public bool AllowsDockerSocket => false;

    public bool AllowsPrivilegedExecution => false;
}

public sealed record WorkspaceCheckResult(
    int ExitCode,
    string EvidenceSha256)
{
    public bool Succeeded => ExitCode == 0;

    public bool IsValid()
    {
        return ExitCode is >= 0 and <= 255 &&
               EvidenceSha256 is { Length: 64 } &&
               EvidenceSha256.All(c =>
                   c is >= '0' and <= '9' or
                        >= 'a' and <= 'f');
    }
}