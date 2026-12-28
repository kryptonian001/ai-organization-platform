using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Organization.Application.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Infrastructure.Security;

if (args.Length != 4)
{
    Console.WriteLine(
        "Expected Docker executable, endpoint, config directory and image ID.");

    return 1;
}

var imageId = args[3];

var employee = new EmployeeExecutionSnapshot(
    "synthetic-organization",
    "synthetic-employee",
    "SoftwareEngineer",
    new ExecutionScopeSnapshot(
        new UsageExecutionContextSnapshot(
            Guid.NewGuid(),
            Guid.NewGuid()),
        new AdvisoryExecutionOrigin(
            "synthetic-owner",
            AdvisoryExecutionPurpose.Delegation)));

// Synthetic artifact identity, not an actual Git revision.

var revision = imageId[7..];

var request = new WorkspaceCheckRequest(
    WorkspaceCheckOperation.BuildImplementation,
    "synthetic-workspace",
    revision);

var constructor = typeof(WorkspaceCheckPlan).GetConstructor(
    BindingFlags.Instance | BindingFlags.NonPublic,
    binder: null,
    [
        typeof(Guid),
        typeof(EmployeeExecutionSnapshot),
        typeof(WorkspaceCheckRequest)
    ],
    modifiers: null);

var plan = (WorkspaceCheckPlan)
    (constructor?.Invoke(
        [Guid.NewGuid(), employee, request])
     ?? throw new InvalidOperationException(
        "Workspace check plan constructor unavailable."));

var approval = new DockerWorkspaceApproval(
    employee.OrganizationId,
    employee.EmployeeId,
    request.WorkspaceId,
    request.Revision,
    request.Operation,
    imageId);

var runner = new ObservingDockerRunner(
    new DockerCliRunner(
        args[0],
        args[1],
        args[2]));

var terminal = new DockerWorkspaceTerminal(
    approval,
    runner);

using var cancellation = new CancellationTokenSource();

Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();

    Console.WriteLine("OWNER CANCELLATION REQUESTED");
};

var stopwatch = Stopwatch.StartNew();

Console.WriteLine($"Invocation: {plan.InvocationId}");

try
{
    var result = await terminal.ExecuteAsync(
        plan,
        cancellation.Token);

    Console.WriteLine($"Exit code: {result.ExitCode}");
    Console.WriteLine($"Evidence SHA-256: {result.EvidenceSha256}");
    Console.WriteLine(terminal.LastEvidenceJson);

    return result.Succeeded ? 0 : 1;
}
catch (OperationCanceledException)
{
    Console.WriteLine(
        cancellation.IsCancellationRequested
            ? "OWNER CANCELLATION OBSERVED"
            : "EXECUTION DEADLINE OBSERVED");

    return 2;
}
catch (Exception exception)
{
    Console.WriteLine(exception);

    return 1;
}
finally
{
    Console.WriteLine($"Elapsed: {stopwatch.Elapsed}");
    Console.WriteLine($"Quarantined: {terminal.IsQuarantined}");
    Console.WriteLine(
        $"Pending container: {terminal.PendingContainerId ?? "None"}");

    Console.WriteLine(
        $"Evidence published: {terminal.LastEvidenceJson != null}");
}

sealed class ObservingDockerRunner(
    IDockerCliRunner inner) : IDockerCliRunner
{
    public async Task<DockerCliResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        Console.WriteLine(
            $"DOCKER OPERATION: {arguments[1]}");

        var result = await inner.RunAsync(
            arguments,
            cancellationToken);

        Console.WriteLine(
            $"DOCKER EXIT CODE: {result.ExitCode}");

        if (arguments[1] == "create" &&
            result.ExitCode == 0)
        {
            Console.WriteLine(
                $"CONTAINER ID: {result.StandardOutput.Trim()}");
        }

        if (arguments[1] == "inspect" &&
            result.ExitCode == 0 &&
            !result.OutputTruncated)
        {
            using var document = JsonDocument.Parse(
                result.StandardOutput);

            var container = document.RootElement[0];

            Console.WriteLine(
                JsonSerializer.Serialize(new
                {
                    Id = container.GetProperty("Id"),
                    Image = container.GetProperty("Image"),
                    HostConfig = container.GetProperty("HostConfig"),
                    Mounts = container.GetProperty("Mounts"),
                    State = container.GetProperty("State"),
                    User = container.GetProperty("Config")
                        .GetProperty("User")
                }));
        }

        if (arguments[1] == "rm")
        {
            Console.WriteLine(
                $"REMOVED CONTAINER: {result.StandardOutput.Trim()}");
        }

        return result;
    }
}