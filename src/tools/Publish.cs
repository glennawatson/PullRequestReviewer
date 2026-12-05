#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property IsAotCompatible=false
#:property PublishAot=false

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;

namespace PullRequestReviewer.Tools;

/// <summary>Publishes the Blazor WebAssembly studio and Native AOT web host into a portable release archive.</summary>
internal static class Publish
{
    /// <summary>Exit code returned when no runtime identifier is supplied.</summary>
    private const int UsageExitCode = 2;

    /// <summary>Exit code returned when a child process terminates due to a signal.</summary>
    private const int SignalFailureExitCode = 1;

    /// <summary>Name of the root MIT licence file.</summary>
    private const string LicenseFileName = "LICENSE";

    /// <summary>Name of the root third-party notices file.</summary>
    private const string ThirdPartyNoticesFileName = "LICENSE_THIRDPARTY";

    /// <summary>Name of the source folder.</summary>
    private const string SrcDirectoryName = "src";

    /// <summary>Name of the release build configuration.</summary>
    private const string ReleaseConfiguration = "Release";

    /// <summary>Target framework published for standalone archives.</summary>
    private const string PublishTargetFramework = "net11.0";

    /// <summary>Entry point for the release bundle publisher.</summary>
    /// <param name="args">Command-line arguments starting with the runtime identifier.</param>
    /// <returns>Zero on success; non-zero on usage or publish failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="args"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an unsupported runtime identifier is supplied.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the repository root or dotnet process cannot be started.</exception>
    private static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Length == 0)
        {
            await Console.Out.WriteLineAsync("dotnet run --file src/tools/Publish.cs -- <runtime-identifier> [dotnet publish arguments]").ConfigureAwait(false);
            return UsageExitCode;
        }

        if (string.Equals(args[0], "--help", StringComparison.Ordinal))
        {
            await Console.Out.WriteLineAsync("dotnet run --file src/tools/Publish.cs -- <runtime-identifier> [dotnet publish arguments]").ConfigureAwait(false);
            return 0;
        }

        var rid = ValidateRuntimeIdentifier(args[0]);
        var root = FindRepositoryRoot();

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        return await PublishBundleAsync(root, rid, args[1..], cancellation.Token).ConfigureAwait(false);
    }

    /// <summary>Validates that the requested runtime identifier is supported.</summary>
    /// <param name="rid">Candidate runtime identifier.</param>
    /// <returns>The validated runtime identifier.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="rid"/> is not supported.</exception>
    private static string ValidateRuntimeIdentifier(string rid) =>
        rid is "linux-x64" or "linux-arm64" or "win-x64" or "win-arm64" or "osx-x64" or "osx-arm64"
            ? rid
            : throw new ArgumentException($"Unsupported runtime identifier '{rid}'.", nameof(rid));

    /// <summary>Publishes the client and web host projects and writes the platform archive.</summary>
    /// <param name="root">Repository root directory.</param>
    /// <param name="rid">Target runtime identifier.</param>
    /// <param name="extraArgs">Additional MSBuild publish properties.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Process exit code.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the dotnet CLI cannot be started.</exception>
    private static async Task<int> PublishBundleAsync(
        string root,
        string rid,
        string[] extraArgs,
        CancellationToken cancellationToken)
    {
        var artifactsRoot = Path.Combine(root, "artifacts");
        var clientStage = Path.Combine(artifactsRoot, $"client-stage-{rid}");
        var hostOutput = Path.Combine(artifactsRoot, rid);

        ResetDirectory(clientStage);
        ResetDirectory(hostOutput);

        string[] clientArgs =
        [
            "publish",
            Path.Combine(root, SrcDirectoryName, "PullRequestReviewer.Client", "PullRequestReviewer.Client.csproj"),
            "-c",
            ReleaseConfiguration,
            "-f",
            PublishTargetFramework,
            "-o",
            clientStage,
            .. extraArgs,
        ];

        var clientExit = await RunDotnetAsync(clientArgs, root, cancellationToken).ConfigureAwait(false);
        if (clientExit != 0)
        {
            return clientExit;
        }

        string[] webArgs =
        [
            "publish",
            Path.Combine(root, SrcDirectoryName, "PullRequestReviewer.Web", "PullRequestReviewer.Web.csproj"),
            "-c",
            ReleaseConfiguration,
            "-f",
            PublishTargetFramework,
            "-r",
            rid,
            "-o",
            hostOutput,
            .. extraArgs,
        ];

        var webExit = await RunDotnetAsync(webArgs, root, cancellationToken).ConfigureAwait(false);
        if (webExit != 0)
        {
            return webExit;
        }

        CopyDirectoryRecursive(Path.Combine(clientStage, "wwwroot"), Path.Combine(hostOutput, "wwwroot"));
        File.Copy(Path.Combine(root, LicenseFileName), Path.Combine(hostOutput, LicenseFileName), overwrite: true);
        File.Copy(Path.Combine(root, ThirdPartyNoticesFileName), Path.Combine(hostOutput, ThirdPartyNoticesFileName), overwrite: true);
        Directory.Delete(clientStage, recursive: true);

        var archivePath = await CreateReleaseArchiveAsync(artifactsRoot, hostOutput, rid, cancellationToken).ConfigureAwait(false);
        await Console.Out.WriteLineAsync($"Published {rid} bundle to {archivePath}".AsMemory(), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Finds the PullRequestReviewer repository root directory.</summary>
    /// <returns>Absolute path to the repository root.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no parent directory contains LICENSE and src.</exception>
    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (IsRepositoryRoot(current.FullName))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        var working = Directory.GetCurrentDirectory();
        return IsRepositoryRoot(working)
            ? working
            : throw new InvalidOperationException("Could not locate the PullRequestReviewer repository root.");
    }

    /// <summary>Checks whether a candidate directory contains the repository markers.</summary>
    /// <param name="directoryPath">Candidate directory path.</param>
    /// <returns><see langword="true"/> when the directory is the repository root.</returns>
    private static bool IsRepositoryRoot(string directoryPath) =>
        File.Exists(Path.Combine(directoryPath, LicenseFileName))
        && Directory.Exists(Path.Combine(directoryPath, SrcDirectoryName));

    /// <summary>Deletes an output directory if it exists and recreates an empty folder.</summary>
    /// <param name="path">Directory path to reset.</param>
    private static void ResetDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }

        _ = Directory.CreateDirectory(path);
    }

    /// <summary>Recursively copies all files and subdirectories to a destination directory.</summary>
    /// <param name="sourceDir">Source directory path.</param>
    /// <param name="destinationDir">Destination directory path.</param>
    private static void CopyDirectoryRecursive(string sourceDir, string destinationDir)
    {
        _ = Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var targetFile = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, targetFile, overwrite: true);
        }

        foreach (var childDir in Directory.EnumerateDirectories(sourceDir))
        {
            var targetChild = Path.Combine(destinationDir, Path.GetFileName(childDir));
            CopyDirectoryRecursive(childDir, targetChild);
        }
    }

    /// <summary>Creates a `.zip` or `.tar.gz` release archive from the published directory.</summary>
    /// <param name="artifactsRoot">Root artifacts directory.</param>
    /// <param name="hostOutput">Published host directory.</param>
    /// <param name="rid">Target runtime identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Path to the created archive file.</returns>
    private static async Task<string> CreateReleaseArchiveAsync(
        string artifactsRoot,
        string hostOutput,
        string rid,
        CancellationToken cancellationToken)
    {
        var archiveDir = Path.Combine(artifactsRoot, "archives");
        _ = Directory.CreateDirectory(archiveDir);

        if (rid.StartsWith("win-", StringComparison.Ordinal))
        {
            var zipPath = Path.Combine(archiveDir, $"pull-request-reviewer-{rid}.zip");
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }

            await ZipFile.CreateFromDirectoryAsync(
                hostOutput,
                zipPath,
                CompressionLevel.Optimal,
                includeBaseDirectory: false,
                cancellationToken).ConfigureAwait(false);
            return zipPath;
        }

        var tarGzPath = Path.Combine(archiveDir, $"pull-request-reviewer-{rid}.tar.gz");
        if (File.Exists(tarGzPath))
        {
            File.Delete(tarGzPath);
        }

        var fileStream = File.Create(tarGzPath);
        await using (fileStream.ConfigureAwait(false))
        {
            var gzipStream = new GZipStream(fileStream, CompressionLevel.Optimal, leaveOpen: false);
            await using (gzipStream.ConfigureAwait(false))
            {
                await TarFile.CreateFromDirectoryAsync(
                    hostOutput,
                    gzipStream,
                    includeBaseDirectory: false,
                    cancellationToken).ConfigureAwait(false);
            }
        }

        return tarGzPath;
    }

    /// <summary>Runs the dotnet CLI with the specified arguments.</summary>
    /// <param name="arguments">CLI arguments to pass to dotnet.</param>
    /// <param name="workingDirectory">Process working directory.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Exit code returned by dotnet.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the process fails to start.</exception>
    private static async Task<int> RunDotnetAsync(
        IReadOnlyList<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("dotnet") { WorkingDirectory = workingDirectory, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start dotnet process.");
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }

        var exitStatus = await process.WaitForExitStatusAsync(cancellationToken).ConfigureAwait(false);
        return exitStatus is { Signal: null, ExitCode: int code } ? code : SignalFailureExitCode;
    }
}
