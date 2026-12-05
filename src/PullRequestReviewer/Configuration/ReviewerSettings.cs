// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Top-level persisted configuration for allowed GitHub owners, local folders, coding agent and tunnels.</summary>
/// <param name="AllowedOwners">Allowed GitHub organisations and personal usernames.</param>
/// <param name="LocalLocations">Optional local disk locations mapped to owners or <c>owner/repo</c> checkouts.</param>
/// <param name="GitHubToken">Optional GitHub token override; when blank, <c>gh auth token</c> is used.</param>
/// <param name="ListenPort">Localhost TCP port the web app listens on.</param>
/// <param name="Agent">Coding CLI agent settings.</param>
/// <param name="Tunnel">Tunnel sharing settings.</param>
[DebuggerDisplay("ReviewerSettings: Owners={AllowedOwners.Count}, Agent={Agent.Kind}")]
public sealed record ReviewerSettings(
    IReadOnlyList<string> AllowedOwners,
    IReadOnlyList<LocalRepoLocation> LocalLocations,
    string? GitHubToken,
    int ListenPort,
    AgentSettings Agent,
    TunnelSettings Tunnel)
{
    /// <summary>Default localhost HTTP port.</summary>
    private const int DefaultListenPortValue = 5180;

    /// <summary>Gets the default localhost HTTP port.</summary>
    public static int DefaultListenPort => DefaultListenPortValue;

    /// <summary>Gets the default <see cref="ReviewerSettings"/> instance.</summary>
    public static ReviewerSettings Default { get; } = new(
        AllowedOwners: [],
        LocalLocations: [],
        GitHubToken: null,
        DefaultListenPortValue,
        AgentSettings.Default,
        TunnelSettings.Default);

    /// <summary>Checks whether <paramref name="owner"/> is in <see cref="AllowedOwners"/>.</summary>
    /// <param name="owner">GitHub organisation or username.</param>
    /// <returns><see langword="true"/> when permitted; otherwise <see langword="false"/>.</returns>
    public bool IsOwnerAllowed(string? owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            return false;
        }

        var trimmed = owner.Trim();
        foreach (var candidate in AllowedOwners)
        {
            if (string.Equals(candidate?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Resolves an existing local checkout path for <paramref name="owner"/>/<paramref name="repo"/> when configured.</summary>
    /// <param name="owner">Repository owner.</param>
    /// <param name="repo">Repository name.</param>
    /// <returns>Full directory path when found on disk; otherwise <see langword="null"/>.</returns>
    public string? TryResolveLocalCheckout(string owner, string repo)
    {
        var cleanOwner = owner?.Trim();
        var cleanRepo = repo?.Trim();
        return GitHub.PullRequestTarget.IsValidSegment(cleanOwner)
            && GitHub.PullRequestTarget.IsValidSegment(cleanRepo)
            ? TryFindExactCheckout($"{cleanOwner}/{cleanRepo}") ?? TryFindOwnerCheckout(cleanOwner, cleanRepo)
            : null;
    }

    /// <summary>Finds an exact <c>owner/repo</c> local directory mapping.</summary>
    /// <param name="slug">Trimmed <c>owner/repo</c> slug.</param>
    /// <returns>Full path when found on disk; otherwise <see langword="null"/>.</returns>
    private string? TryFindExactCheckout(string slug)
    {
        foreach (var loc in LocalLocations)
        {
            if (!string.Equals(loc.Target?.Trim(), slug, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(loc.DirectoryPath))
            {
                continue;
            }

            if (Directory.Exists(loc.DirectoryPath))
            {
                return Path.GetFullPath(loc.DirectoryPath);
            }
        }

        return null;
    }

    /// <summary>Finds a repository subfolder inside an owner-wide local directory mapping.</summary>
    /// <param name="owner">Trimmed owner name.</param>
    /// <param name="repo">Trimmed repository name.</param>
    /// <returns>Full path when found on disk; otherwise <see langword="null"/>.</returns>
    private string? TryFindOwnerCheckout(string owner, string repo)
    {
        foreach (var loc in LocalLocations)
        {
            if (!string.Equals(loc.Target?.Trim(), owner, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(loc.DirectoryPath))
            {
                continue;
            }

            var baseRoot = Path.GetFullPath(loc.DirectoryPath);
            var candidate = Path.GetFullPath(Path.Combine(baseRoot, repo));
            var prefix = baseRoot.EndsWith(Path.DirectorySeparatorChar)
                ? baseRoot
                : $"{baseRoot}{Path.DirectorySeparatorChar}";
            if (candidate.StartsWith(prefix, StringComparison.Ordinal) && Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
