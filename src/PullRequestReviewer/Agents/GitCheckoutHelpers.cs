// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Agents;

/// <summary>Static helpers for checking out a pull request into an isolated temporary folder and cleaning it up afterwards.</summary>
public static class GitCheckoutHelpers
{
    /// <summary>Name of the cloned repository folder inside the run folder.</summary>
    private const string RepositoryFolderName = "repo";

    /// <summary>Length of a full Git SHA-1 commit hash.</summary>
    private const int CommitShaLength = 40;

    /// <summary>Characters of a lowercase commit SHA.</summary>
    private static readonly SearchValues<char> LowerHexDigits = SearchValues.Create("0123456789abcdef");

    /// <summary>Folders holding coding-agent configuration (hooks, MCP servers, settings) that a pull request must not supply.</summary>
    private static readonly HashSet<string> AgentConfigFolders =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".claude", ".codex", ".gemini", ".agents", ".agent", ".cursor", ".windsurf", ".continue", ".roo", ".clinerules",
    ];

    /// <summary>Files holding coding-agent configuration or standing instructions that a pull request must not supply.</summary>
    private static readonly HashSet<string> AgentConfigFiles =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".mcp.json", "CLAUDE.md", "CLAUDE.local.md", "AGENTS.md", "AGENT.md", "GEMINI.md", ".cursorrules", ".windsurfrules",
    ];

    /// <summary>Creates a private temporary folder and checks out <paramref name="target"/> into it.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="settings">Current reviewer settings.</param>
    /// <param name="target">Target pull request.</param>
    /// <param name="environment">Non-interactive Git/GitHub environment variables.</param>
    /// <param name="outputObserver">Optional observer receiving live checkout lines.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The run folder, the checkout folder inside it and the checked-out head commit.</returns>
    /// <exception cref="InvalidOperationException">Thrown when cloning or checking out the pull request fails.</exception>
    public static async Task<PullRequestCheckout> CheckoutPullRequestAsync(
        IProcessRunner processRunner,
        ReviewerSettings settings,
        PullRequestTarget target,
        IReadOnlyDictionary<string, string?> environment,
        IObserver<string>? outputObserver,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(target);
        target.EnsureValid();
        ArgumentNullException.ThrowIfNull(environment);

        var rootDir = Path.Combine(Path.GetTempPath(), "pull-request-reviewer", Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(rootDir);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(rootDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var repoDir = Path.Combine(rootDir, RepositoryFolderName);
        try
        {
            await CloneRepositoryAsync(processRunner, settings, target, repoDir, environment, outputObserver, cancellationToken).ConfigureAwait(false);
            await CheckoutPrBranchAsync(processRunner, target, repoDir, environment, outputObserver, cancellationToken).ConfigureAwait(false);
            var headSha = await ReadHeadShaAsync(processRunner, repoDir, environment, cancellationToken).ConfigureAwait(false);
            var removed = RemoveAgentConfiguration(repoDir);
            outputObserver?.OnNext($"[PullRequestReviewer] Removed {removed} coding-agent configuration entries supplied by the pull request.");
            await WriteDiffAsync(processRunner, target, repoDir, environment, cancellationToken).ConfigureAwait(false);
            return new(rootDir, repoDir, headSha);
        }
        catch
        {
            DeleteDirectoryBestEffort(rootDir);
            throw;
        }
    }

    /// <summary>Deletes a temporary checkout folder while ignoring transient file locks.</summary>
    /// <param name="directoryPath">Directory to remove.</param>
    public static void DeleteDirectoryBestEffort(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return;
        }

        try
        {
            ClearReadOnlyAttributes(directoryPath);
            Directory.Delete(directoryPath, recursive: true);
        }
        catch (Exception ex) when (IsDeleteFailure(ex))
        {
            // Ignore files another process still holds open during teardown.
        }
    }

    /// <summary>Deletes coding-agent configuration folders and files anywhere in <paramref name="repoDir"/> except <c>.git</c>.</summary>
    /// <param name="repoDir">Checked-out repository folder.</param>
    /// <returns>Number of entries removed.</returns>
    public static int RemoveAgentConfiguration(string repoDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoDir);
        var removed = 0;
        var pending = new Stack<string>();
        pending.Push(repoDir);

        while (pending.Count > 0)
        {
            foreach (var entry in new DirectoryInfo(pending.Pop()).EnumerateFileSystemInfos())
            {
                removed += RemoveOrQueue(entry, pending);
            }
        }

        return removed;
    }

    /// <summary>Checks whether <paramref name="exception"/> is a file-system failure that a best-effort delete may ignore.</summary>
    /// <param name="exception">Exception thrown while deleting.</param>
    /// <returns><see langword="true"/> for I/O and access failures.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsDeleteFailure(Exception exception) => exception is IOException or UnauthorizedAccessException;

    /// <summary>Deletes <paramref name="entry"/> when it is agent configuration, or queues it for scanning when it is a real folder.</summary>
    /// <param name="entry">Folder entry.</param>
    /// <param name="pending">Folders still to scan.</param>
    /// <returns>1 when the entry was deleted; otherwise 0.</returns>
    private static int RemoveOrQueue(FileSystemInfo entry, Stack<string> pending)
    {
        if (string.Equals(entry.Name, ".git", StringComparison.Ordinal))
        {
            return 0;
        }

        // Links are never followed, so a link cannot lead the scan (or a delete) outside the checkout.
        var isRealDirectory = entry is DirectoryInfo && entry.LinkTarget is null;
        if (AgentConfigFolders.Contains(entry.Name) || (!isRealDirectory && AgentConfigFiles.Contains(entry.Name)))
        {
            DeleteEntry(entry, isRealDirectory);
            return 1;
        }

        if (!isRealDirectory)
        {
            return 0;
        }

        pending.Push(entry.FullName);
        return 0;
    }

    /// <summary>Deletes a file, link or real folder.</summary>
    /// <param name="entry">Entry to delete.</param>
    /// <param name="isRealDirectory">Whether the entry is a folder rather than a file or link.</param>
    private static void DeleteEntry(FileSystemInfo entry, bool isRealDirectory)
    {
        if (isRealDirectory)
        {
            ClearReadOnlyAttributes(entry.FullName);
            ((DirectoryInfo)entry).Delete(recursive: true);
            return;
        }

        entry.Attributes &= ~FileAttributes.ReadOnly;
        entry.Delete();
    }

    /// <summary>Clears read-only attributes below <paramref name="directoryPath"/> so Windows can delete Git pack files.</summary>
    /// <param name="directoryPath">Folder to update.</param>
    private static void ClearReadOnlyAttributes(string directoryPath)
    {
        // Harmless on Linux and macOS, where it only restores the owner's write bit on files this tool created.
        foreach (var file in new DirectoryInfo(directoryPath).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    /// <summary>Clones the target repository from GitHub, borrowing objects from a mapped local folder when one exists.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="settings">Current settings.</param>
    /// <param name="target">Pull request target.</param>
    /// <param name="destination">Checkout folder path.</param>
    /// <param name="environment">Environment variables.</param>
    /// <param name="observer">Optional output observer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the clone step.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the clone command exits non-zero.</exception>
    private static async Task CloneRepositoryAsync(
        IProcessRunner processRunner,
        ReviewerSettings settings,
        PullRequestTarget target,
        string destination,
        IReadOnlyDictionary<string, string?> environment,
        IObserver<string>? observer,
        CancellationToken cancellationToken)
    {
        // Symlinks are checked out as plain files so a pull request cannot point the agent at files outside the
        // checkout, such as ~/.ssh. Refs always come from GitHub; a mapped local folder only lends Git objects
        // (--dissociate copies them), so the owner's unpushed local branches never reach the checkout.
        var args = new List<string> { "repo", "clone", target.RepoSlug, destination, "--", "--quiet", "--no-tags", "--config", "core.symlinks=false" };
        if (settings.TryResolveLocalCheckout(target.Owner, target.Repository) is { } localSource)
        {
            args.Add("--reference-if-able");
            args.Add(localSource);
            args.Add("--dissociate");
        }

        var cloneResult = await processRunner.RunAsync(new("gh", args, Environment: environment), observer, cancellationToken).ConfigureAwait(false);
        if (!cloneResult.Succeeded)
        {
            throw new InvalidOperationException($"Failed to clone {target.RepoSlug}: {cloneResult.StandardError.Trim()}");
        }
    }

    /// <summary>Checks out the pull request head commit inside <paramref name="workingDirectory"/> via <c>gh pr checkout</c>.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="target">Pull request target.</param>
    /// <param name="workingDirectory">Cloned repository directory.</param>
    /// <param name="environment">Environment variables.</param>
    /// <param name="observer">Optional output observer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the checkout step.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <c>gh pr checkout</c> exits non-zero.</exception>
    private static async Task CheckoutPrBranchAsync(
        IProcessRunner processRunner,
        PullRequestTarget target,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        IObserver<string>? observer,
        CancellationToken cancellationToken)
    {
        var pullNumberText = target.PullNumber.ToString(CultureInfo.InvariantCulture);
        var checkoutSpec = new ProcessSpec(
            "gh",
            ["pr", "checkout", pullNumberText, "--repo", target.RepoSlug, "--detach", "--force"],
            workingDirectory,
            environment);

        var checkoutResult = await processRunner.RunAsync(checkoutSpec, observer, cancellationToken).ConfigureAwait(false);
        if (!checkoutResult.Succeeded)
        {
            throw new InvalidOperationException($"Failed to check out {target.RepoSlug}#{pullNumberText}: {checkoutResult.StandardError.Trim()}");
        }
    }

    /// <summary>Reads the checked-out commit so the posted review is pinned to exactly the code the agent read.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="workingDirectory">Checkout folder.</param>
    /// <param name="environment">Environment variables.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Lowercase 40-character commit SHA.</returns>
    /// <exception cref="InvalidOperationException">Thrown when Git does not report a valid commit.</exception>
    private static async Task<string> ReadHeadShaAsync(
        IProcessRunner processRunner,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        var result = await processRunner
            .RunAsync(new("git", ["rev-parse", "HEAD"], workingDirectory, environment), outputObserver: null, cancellationToken)
            .ConfigureAwait(false);
        var sha = result.StandardOutput.Trim().ToLowerInvariant();
        if (!result.Succeeded || sha.Length != CommitShaLength || sha.AsSpan().ContainsAnyExcept(LowerHexDigits))
        {
            throw new InvalidOperationException("Could not read the checked-out pull request commit.");
        }

        return sha;
    }

    /// <summary>Writes the pull request diff into the checkout for the agent to read.</summary>
    /// <param name="processRunner">Process runner.</param>
    /// <param name="target">Pull request target.</param>
    /// <param name="repoDir">Checkout folder.</param>
    /// <param name="environment">Environment variables.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the write.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <c>gh pr diff</c> fails.</exception>
    private static async Task WriteDiffAsync(
        IProcessRunner processRunner,
        PullRequestTarget target,
        string repoDir,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        var pullNumberText = target.PullNumber.ToString(CultureInfo.InvariantCulture);
        var result = await processRunner
            .RunAsync(new("gh", ["pr", "diff", pullNumberText, "--repo", target.RepoSlug], repoDir, environment), outputObserver: null, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Failed to read the diff of {target.RepoSlug}#{pullNumberText}: {result.StandardError.Trim()}");
        }

        var diffPath = Path.Combine(repoDir, ReviewPromptHelpers.DiffFileName);
        if (File.Exists(diffPath) || Directory.Exists(diffPath))
        {
            throw new InvalidOperationException($"The pull request contains a '{ReviewPromptHelpers.DiffFileName}' entry, which this tool reserves for the diff.");
        }

        await File.WriteAllTextAsync(diffPath, result.StandardOutput, cancellationToken).ConfigureAwait(false);
    }
}
