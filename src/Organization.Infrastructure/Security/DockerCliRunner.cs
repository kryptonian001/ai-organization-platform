using System.Diagnostics;
using System.Text;

namespace Organization.Infrastructure.Security;

public sealed record DockerCliResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool OutputTruncated);

public interface IDockerCliRunner
{
    Task<DockerCliResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken);
}

public sealed class DockerCliRunner : IDockerCliRunner
{
    private const int OutputLimit = 65_536;

    private readonly string _executable;
    private readonly string _endpoint;
    private readonly string _configDirectory;

    public DockerCliRunner(
        string executable,
        string endpoint,
        string configDirectory)
    {
        if (!Path.IsPathFullyQualified(executable) ||
            !File.Exists(executable))
        {
            throw new ArgumentException(
                "An approved Docker executable is required.");
        }

        if (endpoint is not
            ("npipe:////./pipe/docker_engine" or
             "npipe:////./pipe/dockerDesktopLinuxEngine"))
        {
            throw new ArgumentException(
                "Only an approved local Docker endpoint is permitted.");
        }

        if (!Path.IsPathFullyQualified(configDirectory) ||
            !Directory.Exists(configDirectory))
        {
            throw new ArgumentException(
                "An approved Docker configuration directory is required.");
        }

        _executable = executable;
        _endpoint = endpoint;
        _configDirectory = configDirectory;
    }

    public async Task<DockerCliResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (arguments.Count < 2 ||
            arguments[0] != "container" ||
            arguments[1] is not
                ("create" or "inspect" or "start" or "rm"))
        {
            throw new InvalidOperationException(
                "Unsupported Docker operation.");
        }

        if (Directory.EnumerateFileSystemEntries(
                _configDirectory).Any())
        {
            throw new InvalidOperationException(
                "Docker configuration directory must remain empty.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _executable,
            WorkingDirectory = _configDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };

        startInfo.Environment.Clear();

        var systemRoot = Environment.GetEnvironmentVariable(
            "SystemRoot");

        if (!string.IsNullOrWhiteSpace(systemRoot))
        {
            startInfo.Environment["SystemRoot"] = systemRoot;
        }

        startInfo.ArgumentList.Add("--host");
        startInfo.ArgumentList.Add(_endpoint);

        startInfo.ArgumentList.Add("--config");
        startInfo.ArgumentList.Add(_configDirectory);

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process
        {
            StartInfo = startInfo
        };

        if (!process.Start())
        {
            throw new InvalidOperationException(
                "Docker client could not be started.");
        }

        try
        {
            process.StandardInput.Close();

            var stdout = ReadBoundedAsync(
                process.StandardOutput,
                cancellationToken);

            var stderr = ReadBoundedAsync(
                process.StandardError,
                cancellationToken);

            await Task.WhenAll(
                process.WaitForExitAsync(cancellationToken),
                stdout,
                stderr).WaitAsync(cancellationToken);

            var output = await stdout;
            var error = await stderr;

            return new DockerCliResult(
                process.ExitCode,
                output.Text,
                error.Text,
                output.Truncated || error.Truncated);
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);

                using var termination =
                    new CancellationTokenSource(
                        TimeSpan.FromSeconds(5));

                await process.WaitForExitAsync(
                    termination.Token);
            }

            throw;
        }
    }

    private static async Task<(string Text, bool Truncated)>
        ReadBoundedAsync(
            StreamReader reader,
            CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var buffer = new char[4096];
        var truncated = false;

        int count;

        while ((count = await reader.ReadAsync(
                   buffer.AsMemory(),
                   cancellationToken)) > 0)
        {
            var remaining = OutputLimit - builder.Length;
            var accepted = Math.Min(count, remaining);

            if (accepted > 0)
            {
                builder.Append(buffer, 0, accepted);
            }

            truncated |= accepted != count;
        }

        return (builder.ToString(), truncated);
    }
}