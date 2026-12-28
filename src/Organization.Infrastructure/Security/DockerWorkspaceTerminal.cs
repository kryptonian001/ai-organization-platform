using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;

namespace Organization.Infrastructure.Security;

public sealed class DockerWorkspaceTerminal
    : IWorkspaceCheckTerminal
{
    private const string Scratch =
        "rw,nosuid,nodev,size=768m,uid=10001,gid=10001,mode=0700";

    private const string Temporary =
        "rw,nosuid,nodev,size=64m,mode=1777";

    private readonly DockerWorkspaceApproval _approval;
    private readonly IDockerCliRunner _docker;

    private int _active;
    private int _quarantined;

    public bool IsQuarantined =>
        Volatile.Read(ref _quarantined) != 0;

    public string? PendingContainerName { get; private set; }

    public string? PendingContainerId { get; private set; }

    public string? LastEvidenceJson { get; private set; }

    public DockerWorkspaceTerminal(
        DockerWorkspaceApproval approval,
        IDockerCliRunner docker)
    {
        ArgumentNullException.ThrowIfNull(approval);
        ArgumentNullException.ThrowIfNull(docker);

        if (!approval.IsValid())
        {
            throw new ArgumentException(
                "Invalid approved workspace binding.");
        }

        _approval = approval;
        _docker = docker;
    }

    public async Task<WorkspaceCheckResult> ExecuteAsync(
        WorkspaceCheckPlan plan,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(plan);

        if (!_approval.Matches(plan))
        {
            throw new InvalidOperationException(
                "Workspace approval does not match the plan.");
        }

        if (Interlocked.CompareExchange(ref _active, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "Docker workspace terminal is busy.");
        }

        try
        {
            if (IsQuarantined)
            {
                throw new InvalidOperationException(
                    "Docker workspace terminal requires owner review.");
            }

            LastEvidenceJson = null;

            return await ExecuteApprovedAsync(
                plan,
                cancellationToken);
        }
        finally
        {
            Volatile.Write(ref _active, 0);
        }
    }

    private async Task<WorkspaceCheckResult> ExecuteApprovedAsync(
        WorkspaceCheckPlan plan,
        CancellationToken cancellationToken)
    {
        var name = $"aio-workspace-{Guid.NewGuid():N}";
        string? containerId = null;
        string? evidence = null;
        Exception? primaryFailure = null;
        var exitCode = -1;
        var createAttempted = false;
        var ownershipVerified = false;

        using var deadline =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        deadline.CancelAfter(plan.Timeout);

        try
        {
            var arguments = CreateArguments(plan, name);

            deadline.Token.ThrowIfCancellationRequested();

            PendingContainerName = name;
            createAttempted = true;

            var created = await _docker.RunAsync(
                arguments, deadline.Token);

            var returnedId = created.StandardOutput.Trim();

            if (created.ExitCode != 0 ||
                created.OutputTruncated ||
                !IsContainerId(returnedId))
            {
                throw new InvalidOperationException(
                    "Container creation could not be verified.");
            }

            containerId = returnedId;
            PendingContainerId = containerId;

            var before = await InspectAsync(
                containerId, deadline.Token);

            using (var document = JsonDocument.Parse(before))
            {
                var container = document.RootElement[0];

                VerifyOwnership(container, plan, name, containerId);

                ownershipVerified = true;

                VerifyContainer(
                    document.RootElement[0],
                    plan,
                    name,
                    containerId);
            }

            var execution = await _docker.RunAsync(
                ["container", "start", "--attach", containerId],
                deadline.Token);

            if (execution.OutputTruncated)
            {
                throw new InvalidOperationException(
                    "Container evidence exceeds the permitted limit.");
            }

            var after = await InspectAsync(
                containerId, deadline.Token);

            using (var document = JsonDocument.Parse(after))
            {
                var state = document.RootElement[0]
                    .GetProperty("State");

                Require(
                    state.GetProperty("Status").GetString()
                        == "exited");

                exitCode = state.GetProperty("ExitCode").GetInt32();

                Require(exitCode is >= 0 and <= 255);

                Require(
                    string.IsNullOrEmpty(
                        state.GetProperty("Error").GetString()));

                Require(
                    execution.ExitCode == 0 ||
                    execution.ExitCode == exitCode);
            }

            evidence = JsonSerializer.Serialize(new
            {
                plan.InvocationId,
                plan.Employee.OrganizationId,
                plan.Employee.EmployeeId,
                plan.Request.WorkspaceId,
                plan.Request.Revision,
                plan.Request.Operation,
                _approval.ImageId,
                ContainerId = containerId,
                ExitCode = exitCode,
                ConfigurationSha256 = Hash(before),
                FinalStateSha256 = Hash(after),
                execution.StandardOutput,
                execution.StandardError
            });
        }
        catch (Exception exception)
        {
            primaryFailure = exception;
            throw;
        }
        finally
        {
            if (containerId is not null && ownershipVerified)
            {
                try
                {
                    // Independent of the cancelled execution token.
                    using var cleanup =
                        new CancellationTokenSource(
                            TimeSpan.FromSeconds(15));

                    var removed = await _docker.RunAsync(
                        [
                            "container", "rm", "--force",
                            "--volumes", containerId
                        ],
                        cleanup.Token);

                    Require(
                        removed.ExitCode == 0 &&
                        !removed.OutputTruncated &&
                        removed.StandardOutput.Trim() == containerId);

                    PendingContainerName = null;
                    PendingContainerId = null;
                }
                catch (Exception cleanupFailure)
                {
                    Volatile.Write(ref _quarantined, 1);

                    throw new InvalidOperationException(
                        "Container cleanup is unverified. " +
                        "Further execution is blocked.",
                        primaryFailure is null
                            ? cleanupFailure
                            : new AggregateException(
                                primaryFailure,
                                cleanupFailure));
                }
            }
            else if (createAttempted)
            {
                // Creation may have succeeded despite a missing response.
                Volatile.Write(ref _quarantined, 1);
            }
        }

        deadline.Token.ThrowIfCancellationRequested();

        LastEvidenceJson = evidence
            ?? throw new InvalidOperationException(
                "No execution evidence exists.");

        return new WorkspaceCheckResult(
            exitCode,
            Hash(LastEvidenceJson));
    }

    private IReadOnlyList<string> CreateArguments(
        WorkspaceCheckPlan plan,
        string name)
    {
        string[] expected = plan.Request.Operation switch
        {
            WorkspaceCheckOperation.BuildImplementation =>
                ["build", "--no-restore"],

            WorkspaceCheckOperation.TestImplementation or
            WorkspaceCheckOperation.RunIndependentValidation =>
                ["test", "--no-restore"],

            _ => throw new InvalidOperationException(
                "Unsupported workspace operation.")
        };

        Require(plan.Executable == "dotnet");
        Require(plan.Arguments.SequenceEqual(expected));

        return
        [
            "container", "create",
            "--name", name,
            "--label", $"aio.invocation={plan.InvocationId:D}",
            "--platform", "linux/amd64",
            "--pull", "never",
            "--network", "none",
            "--read-only",
            "--user", "10001:10001",
            "--cap-drop", "ALL",
            "--security-opt", "no-new-privileges=true",
            "--memory", "4g",
            "--memory-swap", "4g",
            "--cpus", "2",
            "--pids-limit", "128",
            "--ipc", "private",
            "--restart", "no",
            "--init",
            "--no-healthcheck",
            "--tmpfs", $"/scratch:{Scratch}",
            "--tmpfs", $"/tmp:{Temporary}",
            "--log-driver", "local",
            "--log-opt", "max-size=1m",
            "--log-opt", "max-file=1",
            "--log-opt", "compress=false",
            "--env", "HOME=/scratch",
            "--env", "DOTNET_CLI_HOME=/scratch",
            "--env", "DOTNET_CLI_TELEMETRY_OPTOUT=1",
            "--env", "DOTNET_NOLOGO=1",
            "--workdir", "/workspace",
            "--entrypoint", "dotnet",
            _approval.ImageId,
            ..expected
        ];
    }

    private async Task<string> InspectAsync(
        string containerId,
        CancellationToken cancellationToken)
    {
        var result = await _docker.RunAsync(
            ["container", "inspect", containerId],
            cancellationToken);

        Require(result.ExitCode == 0);
        Require(!result.OutputTruncated);

        return result.StandardOutput;
    }

    private void VerifyContainer(
        JsonElement container,
        WorkspaceCheckPlan plan,
        string name,
        string containerId)
    {
        var host = container.GetProperty("HostConfig");
        var config = container.GetProperty("Config");

        Require(container.GetProperty("Id").GetString()
            == containerId);

        Require(container.GetProperty("Name").GetString()
            == $"/{name}");

        Require(container.GetProperty("Image").GetString()
            == _approval.ImageId);

        Require(config.GetProperty("WorkingDir").GetString()
            == "/workspace");

        Require(config.GetProperty("User").GetString()
            == "10001:10001");

        Require(config.GetProperty("Labels")
            .GetProperty("aio.invocation").GetString()
            == plan.InvocationId.ToString("D"));

        Require(StringArray(config, "Entrypoint")
            .SequenceEqual(["dotnet"]));

        Require(StringArray(config, "Cmd")
            .SequenceEqual(plan.Arguments));

        Require(host.GetProperty("ReadonlyRootfs").GetBoolean());
        Require(!host.GetProperty("Privileged").GetBoolean());

        Require(host.GetProperty("NetworkMode").GetString()
            == "none");

        Require(host.GetProperty("IpcMode").GetString()
            == "private");

        Require(host.GetProperty("PidMode").GetString()
            is "" or "private");

        Require(StringArray(host, "CapDrop")
            .Contains("ALL"));

        Require(StringArray(host, "SecurityOpt")
            .Any(option => option is
                "no-new-privileges" or
                "no-new-privileges=true"));

        Require(host.GetProperty("Memory").GetInt64()
            == 4L * 1024 * 1024 * 1024);

        Require(host.GetProperty("MemorySwap").GetInt64()
            == 4L * 1024 * 1024 * 1024);

        Require(host.GetProperty("NanoCpus").GetInt64()
            == 2_000_000_000L);

        Require(host.GetProperty("PidsLimit").GetInt64()
            == 128);

        Require(IsEmpty(host, "Binds"));
        Require(IsEmpty(host, "Mounts"));
        Require(IsEmpty(host, "VolumesFrom"));
        Require(IsEmpty(host, "Devices"));
        Require(IsEmpty(host, "DeviceRequests"));
        Require(IsEmpty(host, "CapAdd"));
        Require(IsEmpty(host, "PortBindings"));
        Require(IsEmpty(config, "Volumes"));

        var tmpfs = host.GetProperty("Tmpfs");

        Require(tmpfs.EnumerateObject().Count() == 2);

        Require(tmpfs.GetProperty("/scratch").GetString()
            == Scratch);

        Require(tmpfs.GetProperty("/tmp").GetString()
            == Temporary);

        foreach (var mount in container.GetProperty("Mounts")
                     .EnumerateArray())
        {
            Require(mount.GetProperty("Type").GetString()
                == "tmpfs");

            Require(mount.GetProperty("Destination").GetString()
                is "/scratch" or "/tmp");
        }
    }

    private static IEnumerable<string?> StringArray(
        JsonElement element,
        string property)
    {
        return element.GetProperty(property)
            .EnumerateArray()
            .Select(item => item.GetString());
    }

    private static bool IsEmpty(
        JsonElement element,
        string property)
    {
        if (!element.TryGetProperty(property, out var value))
            return true;

        return value.ValueKind switch
        {
            JsonValueKind.Null => true,
            JsonValueKind.Array => value.GetArrayLength() == 0,
            JsonValueKind.Object => !value.EnumerateObject().Any(),
            _ => false
        };
    }

    private static bool IsContainerId(string value) =>
        value.Length == 64 &&
        value.All(c => c is >= '0' and <= '9'
            or >= 'a' and <= 'f');

    private static string Hash(string value) =>
        Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(value)))
            .ToLowerInvariant();

    private static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException(
                "Docker workspace enforcement could not be verified.");
        }
    }

    private static void VerifyOwnership(
    JsonElement container,
    WorkspaceCheckPlan plan,
    string name,
    string containerId)
    {
        Require(
            container.GetProperty("Id").GetString()
                == containerId);

        Require(
            container.GetProperty("Name").GetString()
                == $"/{name}");

        Require(
            container.GetProperty("Config")
                .GetProperty("Labels")
                .GetProperty("aio.invocation")
                .GetString()
                == plan.InvocationId.ToString("D"));
    }
}