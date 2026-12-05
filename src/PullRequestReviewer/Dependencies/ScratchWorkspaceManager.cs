// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Dependencies;

/// <summary>Creates and cleans up isolated per-job scratch folders where the CLI coding agent downloads and checks dependencies.</summary>
[DebuggerDisplay("ScratchWorkspaceManager: Root={_options.GetEffectiveScratchRoot()}")]
public sealed class ScratchWorkspaceManager
{
    /// <summary>The reviewer configuration supplying the scratch root directory.</summary>
    private readonly ReviewerOptions _options;

    /// <summary>Initializes a new instance of the <see cref="ScratchWorkspaceManager"/> class.</summary>
    /// <param name="options">The reviewer configuration supplying the scratch root directory and cleanup policy.</param>
    public ScratchWorkspaceManager(ReviewerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>Creates an isolated scratch workspace for <paramref name="jobId"/> and writes the review brief.</summary>
    /// <param name="jobId">The unique job identifier.</param>
    /// <param name="owner">The repository owner.</param>
    /// <param name="repository">The repository name.</param>
    /// <param name="pullRequest">The pull request metadata.</param>
    /// <param name="detection">The detected dependency update summary.</param>
    /// <param name="cancellationToken">Cancels file creation.</param>
    /// <returns>The prepared scratch workspace metadata.</returns>
    public async Task<PreparedScratchWorkspace> PrepareAsync(
        string jobId,
        string owner,
        string repository,
        GitHubPullRequestDetail pullRequest,
        DependencyDetectionSummary detection,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(detection);
        cancellationToken.ThrowIfCancellationRequested();

        var root = _options.GetEffectiveScratchRoot();
        _ = Directory.CreateDirectory(root);

        var workspacePath = Path.GetFullPath(Path.Combine(root, SanitizePathSegment(jobId)));
        EnsureUnderDirectory(root, workspacePath);
        _ = Directory.CreateDirectory(workspacePath);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                workspacePath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var dependenciesScratchPath = Path.Combine(workspacePath, "dependencies");
        _ = Directory.CreateDirectory(dependenciesScratchPath);

        var briefPath = Path.Combine(workspacePath, "review-context.md");
        var briefMarkdown = BuildBriefMarkdown(owner, repository, pullRequest, detection, dependenciesScratchPath);
        await File.WriteAllTextAsync(briefPath, briefMarkdown, Encoding.UTF8, cancellationToken).ConfigureAwait(false);

        return new(workspacePath, dependenciesScratchPath, briefPath, detection);
    }

    /// <summary>Creates a short-lived directory for staging a previously verified review body file.</summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>The created publish directory path.</returns>
    public string PrepareTemporaryPublishDirectory(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);

        var root = _options.GetEffectiveScratchRoot();
        _ = Directory.CreateDirectory(root);

        var publishDir = Path.GetFullPath(Path.Combine(root, $"publish-{SanitizePathSegment(jobId)}"));
        EnsureUnderDirectory(root, publishDir);
        _ = Directory.CreateDirectory(publishDir);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                publishDir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return publishDir;
    }

    /// <summary>Checks whether the coding agent populated artifacts inside the dependency scratch directory.</summary>
    /// <param name="workspace">The prepared scratch workspace.</param>
    /// <returns>The count of files created inside <see cref="PreparedScratchWorkspace.DependenciesScratchPath"/>.</returns>
    public int CountDownloadedScratchFiles(PreparedScratchWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        EnsureUnderDirectory(_options.GetEffectiveScratchRoot(), workspace.DependenciesScratchPath);

        return Directory.Exists(workspace.DependenciesScratchPath)
            ? Directory.GetFiles(workspace.DependenciesScratchPath, "*", SearchOption.AllDirectories).Length
            : 0;
    }

    /// <summary>Removes a job's scratch directory when cleanup is enabled or explicitly requested.</summary>
    /// <param name="workspacePath">The job workspace path to delete.</param>
    public void CleanupWorkspace(string workspacePath)
    {
        if (string.IsNullOrWhiteSpace(workspacePath))
        {
            return;
        }

        EnsureUnderDirectory(_options.GetEffectiveScratchRoot(), workspacePath);
        if (Directory.Exists(workspacePath))
        {
            Directory.Delete(workspacePath, recursive: true);
        }
    }

    /// <summary>Formats the Markdown context brief written into the job workspace.</summary>
    /// <param name="owner">Input owner value.</param>
    /// <param name="repository">Input repository value.</param>
    /// <param name="pullRequest">Input pull request value.</param>
    /// <param name="detection">Input detection value.</param>
    /// <param name="dependenciesScratchPath">Input dependencies scratch path value.</param>
    /// <returns>Computed result value.</returns>
    private static string BuildBriefMarkdown(
        string owner,
        string repository,
        GitHubPullRequestDetail pullRequest,
        DependencyDetectionSummary detection,
        string dependenciesScratchPath)
    {
        var builder = new StringBuilder();
        _ = builder
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"# Pull Request Review Context: {owner}/{repository}#{pullRequest.Number}"))
            .AppendLine()
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"- **Title:** {pullRequest.Title}"))
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"- **Author:** {pullRequest.User.Login}"))
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"- **Branches:** `{pullRequest.Head.Ref}` -> `{pullRequest.Base.Ref}`"))
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"- **Dependency Update Detected:** {detection.IsDependencyUpdate} ({detection.DetectionReason})"))
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"- **Dependency Scratch Directory:** `{dependenciesScratchPath}`"))
            .AppendLine();

        if (detection.Changes.Count > 0)
        {
            _ = builder.AppendLine("## Detected Dependency Updates").AppendLine();
            foreach (var change in detection.Changes)
            {
                var line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"- **{change.Name}** ({change.Ecosystem} in `{change.SourceFile}`): `{change.PreviousVersion ?? "added"}` -> `{change.NewVersion}`");
                _ = builder.AppendLine(line);
            }

            _ = builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>Replaces path-unsafe characters in <paramref name="raw"/> with underscores.</summary>
    /// <param name="raw">Input raw value.</param>
    /// <returns>Computed result value.</returns>
    private static string SanitizePathSegment(string raw)
    {
        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            _ = builder.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }

        var sanitized = builder.ToString().Trim('_');
        return string.IsNullOrEmpty(sanitized) ? "job" : sanitized;
    }

    /// <summary>Throws if <paramref name="candidatePath"/> resolves outside <paramref name="rootDir"/>.</summary>
    /// <param name="rootDir">Input root dir value.</param>
    /// <param name="candidatePath">Input candidate path value.</param>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="candidatePath"/> escapes <paramref name="rootDir"/>.</exception>
    private static void EnsureUnderDirectory(string rootDir, string candidatePath)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir)) + Path.DirectorySeparatorChar;
        var normalizedCandidate = Path.GetFullPath(candidatePath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        if (!normalizedCandidate.StartsWith(normalizedRoot, comparison))
        {
            throw new InvalidOperationException($"Path '{candidatePath}' escapes configured scratch root '{rootDir}'.");
        }
    }
}
