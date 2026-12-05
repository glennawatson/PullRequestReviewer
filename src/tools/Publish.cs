// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

#:property TargetFramework=net11.0
#:property PublishAot=false

using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;

namespace PullRequestReviewer.Tools;

/// <summary>Publishes self-contained <c>PullRequestReviewer.Web</c> release archives for a target runtime identifier.</summary>
[DebuggerDisplay("Publish")]
internal static class Publish
{
    /// <summary>Exit code returned on invalid arguments.</summary>
    private const int InvalidArgsExitCode = 2;

    /// <summary>Exit code returned when terminated by signal.</summary>
    private const int SignalExitCode = 1;

    /// <summary>Runs <c>dotnet publish</c> for <c>PullRequestReviewer.Web</c> and packages a platform archive under <c>artifacts/archives</c>.</summary>
    /// <param name="arguments">Command-line arguments starting with the target RID (for example <c>linux-x64</c>).</param>
    /// <returns>Process exit code.</returns>
    private static async Task<int> Main(string[] arguments)
    {
        if (arguments.Length == 0 || string.IsNullOrWhiteSpace(arguments[0]))
        {
            await Console.Error.WriteLineAsync("Usage: dotnet run --file src/tools/Publish.cs -- <rid> [extra msbuild args]").ConfigureAwait(false);
            return InvalidArgsExitCode;
        }

        var rid = TryResolveSupportedRid(arguments[0]);
        if (rid is null)
        {
            await Console.Error.WriteLineAsync("Unsupported RID. Expected linux-x64, linux-arm64, win-x64, win-arm64, osx-x64, or osx-arm64.").ConfigureAwait(false);
            return InvalidArgsExitCode;
        }

        var repoRoot = ResolveRepoRoot();
        var webProject = Path.Combine(repoRoot, "src", "PullRequestReviewer.Web", "PullRequestReviewer.Web.csproj");
        var publishDir = Path.Combine(repoRoot, "artifacts", "publish", rid);
        var archivesDir = Path.Combine(repoRoot, "artifacts", "archives");

        RecreateDirectory(publishDir);
        _ = Directory.CreateDirectory(archivesDir);

        var publishArgs = BuildDotnetPublishArgs(webProject, rid, publishDir, arguments);
        var exitCode = await RunDotnetAsync(repoRoot, publishArgs).ConfigureAwait(false);
        if (exitCode != 0)
        {
            return exitCode;
        }

        var archivePath = await CreateArchiveAsync(publishDir, archivesDir, rid).ConfigureAwait(false);
        await Console.Out.WriteLineAsync($"Packaged {archivePath}").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Maps a user-supplied RID argument to a validated constant runtime identifier.</summary>
    /// <param name="rawRid">Raw CLI argument.</param>
    /// <returns>Canonical RID literal, or <see langword="null"/> when unsupported.</returns>
    private static string? TryResolveSupportedRid(string rawRid) =>
        rawRid.Trim().ToLowerInvariant() switch
        {
            "linux-x64" => "linux-x64",
            "linux-arm64" => "linux-arm64",
            "win-x64" => "win-x64",
            "win-arm64" => "win-arm64",
            "osx-x64" => "osx-x64",
            "osx-arm64" => "osx-arm64",
            _ => null,
        };

    /// <summary>Resolves the repository root from the current directory chain.</summary>
    /// <returns>Repository root directory.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <c>src/PullRequestReviewer.slnx</c> cannot be found.</exception>
    private static string ResolveRepoRoot()
    {
        var current = Directory.GetCurrentDirectory();
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (File.Exists(Path.Combine(current, "src", "PullRequestReviewer.slnx")))
            {
                return current;
            }

            current = Directory.GetParent(current)?.FullName;
        }

        throw new InvalidOperationException("Could not locate src/PullRequestReviewer.slnx from current directory.");
    }

    /// <summary>Deletes and recreates <paramref name="directory"/>.</summary>
    /// <param name="directory">Target directory.</param>
    private static void RecreateDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        _ = Directory.CreateDirectory(directory);
    }

    /// <summary>Builds the <c>dotnet publish</c> argument list.</summary>
    /// <param name="projectPath">Path to <c>PullRequestReviewer.Web.csproj</c>.</param>
    /// <param name="rid">Target runtime identifier.</param>
    /// <param name="publishDir">Destination folder.</param>
    /// <param name="rawArgs">Full CLI arguments array.</param>
    /// <returns>Publish arguments.</returns>
    private static List<string> BuildDotnetPublishArgs(
        string projectPath,
        string rid,
        string publishDir,
        string[] rawArgs)
    {
        List<string> list =
        [
            "publish",
            projectPath,
            "-c",
            "Release",
            "-f",
            "net11.0",
            "-r",
            rid,
            "--self-contained",
            "true",
            "-o",
            publishDir,
        ];

        for (var i = 1; i < rawArgs.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(rawArgs[i]))
            {
                list.Add(rawArgs[i]);
            }
        }

        return list;
    }

    /// <summary>Invokes <c>dotnet</c> with <paramref name="arguments"/> and inherits standard streams.</summary>
    /// <param name="workingDirectory">Working directory.</param>
    /// <param name="arguments">CLI arguments.</param>
    /// <returns>Exit code.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <c>dotnet</c> cannot be started.</exception>
    private static async Task<int> RunDotnetAsync(string workingDirectory, IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet") { WorkingDirectory = workingDirectory, UseShellExecute = false };
        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start dotnet publish.");
        var status = await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
        return status is { Signal: null, ExitCode: int code } ? code : SignalExitCode;
    }

    /// <summary>Packages <paramref name="publishDir"/> as <c>.zip</c> on Windows RIDs or <c>.tar.gz</c> on Unix RIDs.</summary>
    /// <param name="publishDir">Published output directory.</param>
    /// <param name="archivesDir">Archive output directory.</param>
    /// <param name="rid">Target RID.</param>
    /// <returns>Created archive path.</returns>
    private static async Task<string> CreateArchiveAsync(string publishDir, string archivesDir, string rid)
    {
        if (rid.StartsWith("win-", StringComparison.OrdinalIgnoreCase))
        {
            var zipPath = Path.Combine(archivesDir, $"PullRequestReviewer-{rid}.zip");
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }

            await ZipFile.CreateFromDirectoryAsync(
                publishDir,
                zipPath,
                CompressionLevel.Optimal,
                includeBaseDirectory: false,
                CancellationToken.None).ConfigureAwait(false);
            return zipPath;
        }

        var tarGzPath = Path.Combine(archivesDir, $"PullRequestReviewer-{rid}.tar.gz");
        if (File.Exists(tarGzPath))
        {
            File.Delete(tarGzPath);
        }

        var fileStream = File.Create(tarGzPath);
        await using (fileStream.ConfigureAwait(false))
        {
            var gzipStream = new GZipStream(fileStream, CompressionLevel.Optimal);
            await using (gzipStream.ConfigureAwait(false))
            {
                await TarFile.CreateFromDirectoryAsync(
                    publishDir,
                    gzipStream,
                    includeBaseDirectory: false,
                    CancellationToken.None).ConfigureAwait(false);
            }
        }

        return tarGzPath;
    }
}
