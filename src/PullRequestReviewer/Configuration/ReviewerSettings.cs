// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Top-level persisted configuration for allowed GitHub owners, local folders, coding agent and tunnels.</summary>
/// <param name="AllowedOwners">Allowed GitHub organisations and personal usernames.</param>
/// <param name="LocalLocations">Optional local disk locations mapped to owners or <c>owner/repo</c> checkouts.</param>
/// <param name="GitHubToken">Optional GitHub token override; when blank, <c>gh auth token</c> is used.</param>
/// <param name="ListenPort">Loopback TCP port for the owner's own browser. Never point a tunnel at it.</param>
/// <param name="Agent">Coding CLI agent settings.</param>
/// <param name="Tunnel">Tunnel sharing settings.</param>
/// <param name="GuestListenPort">Loopback TCP port tunnels forward to; every request on it is a collaborator that must sign in. Zero uses <see cref="DefaultGuestListenPort"/>.</param>
/// <param name="AllowGuestPrivateRepositories">Whether collaborators may request reviews of private repositories.</param>
/// <param name="AllowedRepositories">Single repositories (<c>owner/repo</c>) allowed without allowing their whole owner.</param>
[DebuggerDisplay("ReviewerSettings: Owners={AllowedOwners.Count}, Agent={Agent.Kind}")]
public sealed record ReviewerSettings(
    IReadOnlyList<string> AllowedOwners,
    IReadOnlyList<LocalRepoLocation> LocalLocations,
    string? GitHubToken,
    int ListenPort,
    AgentSettings Agent,
    TunnelSettings Tunnel,
    int GuestListenPort = 0,
    bool AllowGuestPrivateRepositories = false,
    IReadOnlyList<string>? AllowedRepositories = null)
{
    /// <summary>Default localhost HTTP port.</summary>
    private const int DefaultListenPortValue = 5180;

    /// <summary>Default loopback port tunnels forward to.</summary>
    private const int DefaultGuestListenPortValue = 5181;

    /// <summary>Gets the default localhost HTTP port.</summary>
    public static int DefaultListenPort => DefaultListenPortValue;

    /// <summary>Gets the default loopback port tunnels forward to.</summary>
    public static int DefaultGuestListenPort => DefaultGuestListenPortValue;

    /// <summary>Gets the default <see cref="ReviewerSettings"/> instance.</summary>
    public static ReviewerSettings Default { get; } = new(
        AllowedOwners: [],
        LocalLocations: [],
        GitHubToken: null,
        DefaultListenPortValue,
        AgentSettings.Default,
        TunnelSettings.Default);

    /// <summary>Gets the single repositories allowed, never <see langword="null"/>.</summary>
    public IReadOnlyList<string> RepositoryAllowList => AllowedRepositories ?? [];

    /// <summary>Gets the owner port in use.</summary>
    public int EffectiveListenPort => ListenPort > 0 ? ListenPort : DefaultListenPortValue;

    /// <summary>Gets the collaborator port in use; it never equals <see cref="EffectiveListenPort"/>.</summary>
    public int EffectiveGuestListenPort
    {
        get
        {
            var port = GuestListenPort > 0 ? GuestListenPort : DefaultGuestListenPortValue;
            return port == EffectiveListenPort ? EffectiveListenPort + 1 : port;
        }
    }

    /// <summary>Checks whether <paramref name="owner"/>/<paramref name="repo"/> may be reviewed: its owner is allowed, or it is listed on its own.</summary>
    /// <param name="owner">Repository owner.</param>
    /// <param name="repo">Repository name.</param>
    /// <returns><see langword="true"/> when the owner has made it available.</returns>
    public bool IsRepositoryAllowed(string? owner, string? repo)
    {
        if (IsOwnerAllowed(owner))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
        {
            return false;
        }

        var slug = $"{owner.Trim()}/{repo.Trim()}";
        foreach (var candidate in RepositoryAllowList)
        {
            if (string.Equals(candidate?.Trim(), slug, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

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
