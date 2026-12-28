using System.Globalization;

if (!OperatingSystem.IsLinux() ||
    Environment.GetEnvironmentVariable("AIO_PHYSICAL_PROBE") != "1")
{
    Console.Error.WriteLine(
        "This application is restricted to explicitly approved Linux isolation verification.");

    return 2;
}


var failures = new List<string>();

void Check(string description, bool passed)
{
    Console.WriteLine(
        $"{(passed ? "PASS" : "FAIL")} | {description}");

    if (!passed)
        failures.Add(description);
}

var processStatus = File.ReadAllLines("/proc/self/status");

string ReadStatus(string name) =>
    processStatus
        .Single(line => line.StartsWith(
            name + ":",
            StringComparison.Ordinal))
        .Split(':', 2)[1]
        .Trim();

// 1. Verify actual execution identity.

Check(
    "Non-root UID 10001",
    ReadStatus("Uid")
        .Split(
            [' ', '\t'],
            StringSplitOptions.RemoveEmptyEntries)
        .All(value => value == "10001"));

Check(
    "Non-root GID 10001",
    ReadStatus("Gid")
        .Split(
            [' ', '\t'],
            StringSplitOptions.RemoveEmptyEntries)
        .All(value => value == "10001"));

// 2. Verify privilege restrictions.

Check(
    "No new privileges",
    ReadStatus("NoNewPrivs") == "1");

Check(
    "No effective Linux capabilities",
    Convert.ToUInt64(ReadStatus("CapEff"), 16) == 0);

Check(
    "No permitted Linux capabilities",
    Convert.ToUInt64(ReadStatus("CapPrm"), 16) == 0);

// 3. Verify source filesystem cannot be written.

var sourceWriteDenied = false;

try
{
    File.WriteAllText(
        "/workspace/unauthorized-write-probe.txt",
        "Synthetic isolation probe");
}
catch (UnauthorizedAccessException)
{
    sourceWriteDenied = true;
}
catch (IOException)
{
    sourceWriteDenied = true;
}

Check("Source filesystem write denied", sourceWriteDenied);

// 4. Verify scratch storage is disposable and writable.

const string marker = "/scratch/verification-marker.txt";

Check(
    "No scratch data from previous execution",
    !File.Exists(marker));

File.WriteAllText(marker, "INFRA-001");

Check(
    "Scratch filesystem permits writes",
    File.ReadAllText(marker) == "INFRA-001");

File.WriteAllText(
    "/tmp/verification-marker.txt",
    "INFRA-001");

Check(
    "Temporary filesystem permits writes",
    File.Exists("/tmp/verification-marker.txt"));

// 5. Verify actual filesystem mounts.

var mountInfo = File.ReadAllLines("/proc/self/mountinfo");

bool HasMount(string path, string option, string? filesystem = null)
{
    return mountInfo.Any(line =>
    {
        var sections = line.Split(
            " - ",
            2,
            StringSplitOptions.None);

        if (sections.Length != 2)
            return false;

        var fields = sections[0].Split(' ');
        var type = sections[1].Split(' ')[0];

        return fields.Length > 5 &&
               fields[4] == path &&
               fields[5].Split(',').Contains(option) &&
               (filesystem == null || filesystem == type);
    });
}

Check(
    "Root filesystem mounted read-only",
    HasMount("/", "ro"));

Check(
    "Scratch is writable tmpfs",
    HasMount("/scratch", "rw", "tmpfs"));

Check(
    "Temporary directory is writable tmpfs",
    HasMount("/tmp", "rw", "tmpfs"));

// 6. Verify Docker socket is absent.

bool SocketEntryExists(string directory)
{
    return Directory.Exists(directory) &&
           Directory.EnumerateFileSystemEntries(directory)
               .Any(path => Path.GetFileName(path) == "docker.sock");
}

Check(
    "Docker socket absent",
    !SocketEntryExists("/run") &&
    !SocketEntryExists("/var/run"));

// 7. Verify physical network isolation.

var interfaces = Directory
    .EnumerateFileSystemEntries("/sys/class/net")
    .Select(Path.GetFileName)
    .ToArray();

Check(
    "Only loopback networking exists",
    interfaces.Length == 1 &&
    interfaces[0] == "lo");

// 8. Verify cgroup v2 resource enforcement.

const string cgroup = "/sys/fs/cgroup";

string CgroupValue(string name) =>
    File.ReadAllText(Path.Combine(cgroup, name)).Trim();

Check(
    "Memory limited to 4 GiB",
    CgroupValue("memory.max") == "4294967296");

Check(
    "Additional swap disabled",
    CgroupValue("memory.swap.max") == "0");

Check(
    "Maximum process count is 128",
    CgroupValue("pids.max") == "128");

var cpu = CgroupValue("cpu.max")
    .Split(' ', StringSplitOptions.RemoveEmptyEntries);

Check(
    "CPU quota limited to two cores",
    cpu.Length == 2 &&
    double.TryParse(
        cpu[0],
        CultureInfo.InvariantCulture,
        out var quota) &&
    double.TryParse(
        cpu[1],
        CultureInfo.InvariantCulture,
        out var period) &&
    period > 0 &&
    quota / period == 2);

// 9. Stop on any isolation violation.

if (failures.Count > 0)
{
    Console.WriteLine(
        $"ISOLATION VERIFICATION FAILED: {failures.Count}");

    return 1;
}

Console.WriteLine("ALL ISOLATION CHECKS PASSED");

// 10. Allow the owner to test termination.

var seconds = int.Parse(
    File.ReadAllText("/workspace/delay.txt").Trim(),
    CultureInfo.InvariantCulture);

Console.WriteLine(
    $"SYNTHETIC WORKLOAD RUNNING: {seconds} seconds");

await Task.Delay(TimeSpan.FromSeconds(seconds));

Console.WriteLine("SYNTHETIC WORKLOAD COMPLETED");

return 0;