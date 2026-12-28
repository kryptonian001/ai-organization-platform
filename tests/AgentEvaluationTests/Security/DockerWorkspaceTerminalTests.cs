using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Organization.Application.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Infrastructure.Security;

namespace AgentEvaluationTests.Security;

public sealed class DockerWorkspaceTerminalTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string EmployeeId = "synthetic-employee-software";
    private const string WorkspaceId = "synthetic-engineering-workspace";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private const string ImageId = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string ContainerId = "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789";

    [Theory]
    [InlineData(WorkspaceCheckOperation.BuildImplementation)]
    [InlineData(WorkspaceCheckOperation.TestImplementation)]
    [InlineData(WorkspaceCheckOperation.RunIndependentValidation)]
    public async Task FixedOperationUsesOnlyAuthorizedArgumentsAndHardenedContainer(
        WorkspaceCheckOperation operation)
    {
        var plan = CreatePlan(operation);
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0);
        var terminal = CreateTerminal(runner, operation);

        var result = await terminal.ExecuteAsync(plan, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        var create = runner.Calls.Single(call => call.Arguments[1] == "create");
        Assert.Equal("container", create.Arguments[0]);
        Assert.Equal("create", create.Arguments[1]);
        Assert.Contains(create.Arguments, argument => argument == "--pull");
        Assert.Contains(create.Arguments, argument => argument == "never");

        var expectedArguments = operation == WorkspaceCheckOperation.BuildImplementation
            ? new[] { "build", "--no-restore" }
            : new[] { "test", "--no-restore" };
        Assert.Equal(expectedArguments, create.Arguments.TakeLast(2));

        Assert.Contains(create.Arguments, argument => argument == "--read-only");
        Assert.Contains(create.Arguments, argument => argument == "--network");
        Assert.Contains(create.Arguments, argument => argument == "none");
        Assert.Contains(create.Arguments, argument => argument == "10001:10001");
        Assert.Contains(create.Arguments, argument => argument == "ALL");
        Assert.Contains(create.Arguments, argument => argument == "no-new-privileges=true");
        Assert.Contains(create.Arguments, argument => argument == "4g");
        Assert.Contains(create.Arguments, argument => argument == "2");
        Assert.Contains(create.Arguments, argument => argument == "128");
        Assert.Contains(create.Arguments, argument => argument == "/scratch:rw,nosuid,nodev,size=768m,uid=10001,gid=10001,mode=0700");
        Assert.Contains(create.Arguments, argument => argument == "/tmp:rw,nosuid,nodev,size=64m,mode=1777");

        Assert.Contains("local", create.Arguments);
        Assert.Contains("max-size=1m", create.Arguments);
        Assert.Contains("max-file=1", create.Arguments);
        Assert.Contains("compress=false", create.Arguments);

        Assert.DoesNotContain(create.Arguments, argument =>
            argument.Contains("-v", StringComparison.OrdinalIgnoreCase) ||
            argument.Contains("--publish", StringComparison.OrdinalIgnoreCase) ||
            argument.Contains("--privileged", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(create.Arguments, argument => argument == "dotnet");

        var inspectIndex = runner.Calls.FindIndex(call => call.Arguments[1] == "inspect");
        var startIndex = runner.Calls.FindIndex(call => call.Arguments[1] == "start");
        Assert.True(inspectIndex >= 0 && startIndex > inspectIndex);
        Assert.Equal(1, runner.Calls.Count(call => call.Arguments[1] == "start"));
    }

    [Fact]
    public async Task ContainerInspectionOccursBeforeStartAndMalformedEvidencePreventsStart()
    {
        var plan = CreatePlan(WorkspaceCheckOperation.BuildImplementation);
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0)
        {
            InspectionMutator = json => json.Replace(ContainerId, new string('0', 64), StringComparison.Ordinal)
        };
        var terminal = CreateTerminal(runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            terminal.ExecuteAsync(plan, TestContext.Current.CancellationToken));

        Assert.DoesNotContain(runner.Calls, call => call.Arguments[1] == "start");
        Assert.DoesNotContain(runner.Calls, call => call.Arguments[1] == "rm");
        Assert.True(terminal.IsQuarantined);
    }

    [Fact]
    public async Task ConfigurationMismatchWithVerifiedOwnershipDeniesExecutionAndRemovesContainer()
    {
        var plan = CreatePlan(WorkspaceCheckOperation.BuildImplementation);
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0)
        {
            InspectionMutator = json => json.Replace(
                "\"ReadonlyRootfs\":true",
                "\"ReadonlyRootfs\":false",
                StringComparison.Ordinal)
        };
        var terminal = CreateTerminal(runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            terminal.ExecuteAsync(plan, TestContext.Current.CancellationToken));

        Assert.DoesNotContain(runner.Calls, call => call.Arguments[1] == "start");
        Assert.Equal(1, runner.CleanupCount);
        var removal = Assert.Single(runner.Calls, call => call.Arguments[1] == "rm");
        Assert.Equal(ContainerId, removal.Arguments[4]);
        Assert.False(terminal.IsQuarantined);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("abcdef0123456789abcdef0123456789abcdef0123456789abcdef012345678g")]
    public async Task MalformedContainerIdentityDeniesExecution(string returnedId)
    {
        var runner = new SyntheticDockerRunner(returnedId, exitCode: 0);
        var terminal = CreateTerminal(runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            terminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));

        Assert.False(runner.Calls.Any(call => call.Arguments[1] is "inspect" or "start"));
        Assert.True(terminal.IsQuarantined);
    }

    [Fact]
    public async Task FailedOrAmbiguousCreationDeniesExecutionAndQuarantinesTerminal()
    {
        var failed = new SyntheticDockerRunner(ContainerId, exitCode: 1)
        {
            FailCreate = true
        };
        var failedTerminal = CreateTerminal(failed);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failedTerminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));
        Assert.True(failedTerminal.IsQuarantined);

        var ambiguous = new SyntheticDockerRunner("", exitCode: 0, ambiguousCreate: true);
        var ambiguousTerminal = CreateTerminal(ambiguous);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ambiguousTerminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));
        Assert.True(ambiguousTerminal.IsQuarantined);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ambiguousTerminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TruncatedExecutionOutputDeniesAcceptanceAndCleansUp()
    {
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0)
        {
            TruncateStart = true
        };
        var terminal = CreateTerminal(runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            terminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));

        Assert.Null(terminal.LastEvidenceJson);
        Assert.True(runner.Calls.Any(call => call.Arguments[1] == "rm"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(23)]
    [InlineData(255)]
    public async Task ActualContainerExitStatusIsPreserved(int exitCode)
    {
        var runner = new SyntheticDockerRunner(ContainerId, exitCode);
        var terminal = CreateTerminal(runner);

        var result = await terminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken);

        Assert.Equal(exitCode, result.ExitCode);
        Assert.Equal(exitCode == 0, result.Succeeded);
    }

    [Fact]
    public async Task EvidenceIsCorrelatedDigestBackedAndPublishedAfterCleanup()
    {
        var plan = CreatePlan();
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0);
        var terminal = CreateTerminal(runner);

        var result = await terminal.ExecuteAsync(plan, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid());
        Assert.NotNull(terminal.LastEvidenceJson);
        using var document = JsonDocument.Parse(terminal.LastEvidenceJson);
        var root = document.RootElement;
        Assert.Equal(plan.InvocationId, root.GetProperty("InvocationId").GetGuid());
        Assert.Equal(OrganizationId, root.GetProperty("OrganizationId").GetString());
        Assert.Equal(EmployeeId, root.GetProperty("EmployeeId").GetString());
        Assert.Equal(WorkspaceId, root.GetProperty("WorkspaceId").GetString());
        Assert.Equal(Revision, root.GetProperty("Revision").GetString());
        Assert.Equal(WorkspaceCheckOperation.BuildImplementation, (WorkspaceCheckOperation)root.GetProperty("Operation").GetInt32());
        Assert.Equal(ImageId, root.GetProperty("ImageId").GetString());
        Assert.Equal(ContainerId, root.GetProperty("ContainerId").GetString());

        var recomputed = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(terminal.LastEvidenceJson))).ToLowerInvariant();
        Assert.Equal(recomputed, result.EvidenceSha256);

        var cleanupIndex = runner.Calls.FindIndex(call => call.Arguments[1] == "rm");
        Assert.True(cleanupIndex >= 0);
        Assert.Equal(1, runner.CleanupCount);
        Assert.True(runner.Calls[cleanupIndex].CompletedBeforeReturn);
    }

    [Fact]
    public async Task CancellationUsesIndependentCleanupTokenAndQuarantinesFailedCleanup()
    {
        var cancelled = new CancellationTokenSource();
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0)
        {
            CancellationSource = cancelled,
            CleanupTokenMustNotBeCancelled = true
        };
        var terminal = CreateTerminal(runner);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            terminal.ExecuteAsync(CreatePlan(), cancelled.Token));
        Assert.True(runner.Calls.Any(call => call.Arguments[1] == "rm"));

        var failedCleanup = new SyntheticDockerRunner(ContainerId, exitCode: 0)
        {
            FailCleanup = true
        };
        var failedTerminal = CreateTerminal(failedCleanup);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failedTerminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));
        Assert.True(failedTerminal.IsQuarantined);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failedTerminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ConcurrentExecutionIsDeniedWhileTerminalIsActive()
    {
        var createEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCreate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0)
        {
            CreateEntered = createEntered,
            ReleaseCreate = releaseCreate
        };
        var terminal = CreateTerminal(runner);

        var first = terminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken);
        await createEntered.Task;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            terminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken));

        releaseCreate.SetResult();
        await first;
    }

    [Fact]
    public async Task CleanupRemovesOnlyExactCreatedContainerIdentity()
    {
        var runner = new SyntheticDockerRunner(ContainerId, exitCode: 0);
        var terminal = CreateTerminal(runner);

        await terminal.ExecuteAsync(CreatePlan(), TestContext.Current.CancellationToken);

        var removal = Assert.Single(runner.Calls.Where(call => call.Arguments[1] == "rm"));
        Assert.Equal(new[] { "container", "rm", "--force", "--volumes", ContainerId }, removal.Arguments);
        Assert.Equal(1, runner.CleanupCount);
    }

    private static DockerWorkspaceTerminal CreateTerminal(
        SyntheticDockerRunner runner,
        WorkspaceCheckOperation operation = WorkspaceCheckOperation.BuildImplementation) =>
        new(CreateApproval(operation), runner);

    private static DockerWorkspaceApproval CreateApproval(
        WorkspaceCheckOperation operation = WorkspaceCheckOperation.BuildImplementation) =>
        new(OrganizationId, EmployeeId, WorkspaceId, Revision,
            operation, ImageId);

    private static WorkspaceCheckPlan CreatePlan(
        WorkspaceCheckOperation operation = WorkspaceCheckOperation.BuildImplementation)
    {
        var employee = new EmployeeExecutionSnapshot(
            OrganizationId,
            EmployeeId,
            "synthetic-agent-software",
            new ExecutionScopeSnapshot(
                new UsageExecutionContextSnapshot(
                    Guid.Parse("d2000000-0000-0000-0000-000000000001"),
                    Guid.Parse("d3000000-0000-0000-0000-000000000001")),
                new AdvisoryExecutionOrigin(
                    "synthetic-operator",
                    AdvisoryExecutionPurpose.Delegation)));
        var request = new WorkspaceCheckRequest(operation, WorkspaceId, Revision);
        var constructor = typeof(WorkspaceCheckPlan).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Guid), typeof(EmployeeExecutionSnapshot), typeof(WorkspaceCheckRequest)],
            modifiers: null);
        Assert.NotNull(constructor);
        return Assert.IsType<WorkspaceCheckPlan>(constructor.Invoke(
            [Guid.Parse("d1000000-0000-0000-0000-000000000001"), employee, request]));
    }

    private sealed class SyntheticDockerRunner(
        string createdIdentity,
        int exitCode,
        bool ambiguousCreate = false) : IDockerCliRunner
    {
        internal sealed record Call(int Ordinal, IReadOnlyList<string> Arguments, bool CompletedBeforeReturn);

        internal List<Call> Calls { get; } = [];
        internal int CleanupCount { get; private set; }
        internal Func<string, string>? InspectionMutator { get; init; }
        internal bool TruncateStart { get; init; }
        internal bool ThrowOnStart { get; init; }
        internal bool FailCleanup { get; init; }
        internal bool FailCreate { get; init; }
        internal bool CleanupTokenMustNotBeCancelled { get; init; }
        internal CancellationTokenSource? CancellationSource { get; init; }
        internal TaskCompletionSource? CreateEntered { get; init; }
        internal TaskCompletionSource? ReleaseCreate { get; init; }

        private int _ordinal;
        private int _inspectCount;
        private string _createdName = "";
        private IReadOnlyList<string> _createdCommand = ["build", "--no-restore"];

        public async Task<DockerCliResult> RunAsync(
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken)
        {
            var ordinal = ++_ordinal;
            var operation = arguments[1];

            switch (operation)
            {
                case "create":
                    Calls.Add(new Call(ordinal, arguments.ToArray(), true));
                    var nameIndex = arguments.ToArray().ToList().IndexOf("--name") + 1;
                    _createdName = arguments[nameIndex];
                    _createdCommand = arguments.TakeLast(2).ToArray();
                    if (CreateEntered is not null)
                    {
                        CreateEntered.TrySetResult();
                        await ReleaseCreate!.Task;
                    }
                    CancellationSource?.Cancel();
                    return new DockerCliResult(
                        FailCreate || ambiguousCreate || createdIdentity.Length != 64 || !createdIdentity.All(IsHex) ? 1 : 0,
                        ambiguousCreate ? "" : createdIdentity,
                        "",
                        false);

                case "inspect":
                    _inspectCount++;
                    var json = _inspectCount == 1
                        ? BuildBeforeInspection(arguments[2])
                        : BuildAfterInspection(arguments[2]);
                    if (InspectionMutator is not null)
                    {
                        json = InspectionMutator(json);
                    }
                    Calls.Add(new Call(ordinal, arguments.ToArray(), true));
                    return new DockerCliResult(0, json, "", false);

                case "start":
                    if (ThrowOnStart || cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }
                    Calls.Add(new Call(ordinal, arguments.ToArray(), true));
                    if (TruncateStart)
                    {
                        return new DockerCliResult(exitCode, "", "", true);
                    }
                    return new DockerCliResult(exitCode, "synthetic-container-output", "", false);

                case "rm":
                    CleanupCount++;
                    if (CleanupTokenMustNotBeCancelled)
                    {
                        Assert.False(cancellationToken.IsCancellationRequested);
                    }
                    Calls.Add(new Call(ordinal, arguments.ToArray(), true));
                    if (FailCleanup)
                    {
                        return new DockerCliResult(1, "", "cleanup failed", false);
                    }
                    return new DockerCliResult(0, arguments[4], "", false);

                default:
                    throw new InvalidOperationException("Unexpected synthetic Docker operation.");
            }

            bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f';
        }

        private string BuildBeforeInspection(string containerId)
        {
            return JsonSerializer.Serialize(new object[]
            {
                new
                {
                    Id = containerId,
                    Name = $"/{_createdName}",
                    Image = ImageId,
                    HostConfig = new
                    {
                        ReadonlyRootfs = true,
                        Privileged = false,
                        NetworkMode = "none",
                        IpcMode = "private",
                        PidMode = "",
                        CapDrop = new[] { "ALL" },
                        SecurityOpt = new[] { "no-new-privileges=true" },
                        Memory = 4L * 1024 * 1024 * 1024,
                        MemorySwap = 4L * 1024 * 1024 * 1024,
                        NanoCpus = 2_000_000_000L,
                        PidsLimit = 128,
                        Binds = Array.Empty<string>(),
                        Mounts = Array.Empty<object>(),
                        VolumesFrom = Array.Empty<string>(),
                        Devices = Array.Empty<object>(),
                        DeviceRequests = Array.Empty<object>(),
                        CapAdd = Array.Empty<string>(),
                        PortBindings = new Dictionary<string, object>(),
                        Tmpfs = new Dictionary<string, string>
                        {
                            ["/scratch"] = "rw,nosuid,nodev,size=768m,uid=10001,gid=10001,mode=0700",
                            ["/tmp"] = "rw,nosuid,nodev,size=64m,mode=1777"
                        }
                    },
                    Config = new
                    {
                        WorkingDir = "/workspace",
                        User = "10001:10001",
                        Labels = new Dictionary<string, string>
                        {
                            ["aio.invocation"] = "d1000000-0000-0000-0000-000000000001"
                        },
                        Entrypoint = new[] { "dotnet" },
                        Cmd = _createdCommand,
                        Volumes = new Dictionary<string, object>()
                    },
                    Mounts = new object[]
                    {
                        new { Type = "tmpfs", Destination = "/scratch" },
                        new { Type = "tmpfs", Destination = "/tmp" }
                    }
                }
            });
        }

        private string BuildAfterInspection(string containerId) =>
            JsonSerializer.Serialize(new object[]
            {
                new
                {
                    Id = containerId,
                    State = new
                    {
                        Status = "exited",
                        ExitCode = exitCode,
                        Error = ""
                    }
                }
            });

        private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f';
    }
}
