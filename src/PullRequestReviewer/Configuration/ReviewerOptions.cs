// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Configures allowed GitHub sources, local checkout locations, scratch storage, agent execution and tunnel security.</summary>
[DebuggerDisplay("ReviewerOptions: Orgs={AllowedOrganisations.Count}, Personal={AllowedPersonalOwners.Count}")]
public sealed record ReviewerOptions
{
    /// <summary>Default maximum concurrent review jobs on the local machine.</summary>
    private const int DefaultMaxConcurrentReviewsValue = 2;

    /// <summary>Default loopback port serving the local PC owner administration and review UI.</summary>
    private const int DefaultOwnerPortValue = 5179;

    /// <summary>Default loopback port serving the isolated remote guest interface.</summary>
    private const int DefaultGuestPortValue = 5180;

    /// <summary>Gets the default maximum concurrent review jobs on the local machine.</summary>
    public static int DefaultMaxConcurrentReviews => DefaultMaxConcurrentReviewsValue;

    /// <summary>Gets the default loopback port serving the local PC owner administration and review UI.</summary>
    public static int DefaultOwnerPort => DefaultOwnerPortValue;

    /// <summary>Gets the default loopback port serving the isolated remote guest interface.</summary>
    public static int DefaultGuestPort => DefaultGuestPortValue;

    /// <summary>Gets the GitHub organisations whose repositories may be listed and reviewed.</summary>
    public IReadOnlyList<string> AllowedOrganisations { get; init; } = [];

    /// <summary>Gets the personal GitHub usernames whose repositories may be listed and reviewed.</summary>
    public IReadOnlyList<string> AllowedPersonalOwners { get; init; } = [];

    /// <summary>Gets optional local disk locations mapped to allowed owners or specific <c>owner/repo</c> checkouts.</summary>
    public IReadOnlyList<LocalRepositoryMapping> LocalRepositoryLocations { get; init; } = [];

    /// <summary>Gets the loopback port reserved strictly for local owner administration.</summary>
    public int OwnerPort { get; init; } = DefaultOwnerPortValue;

    /// <summary>Gets the dedicated loopback port exposed to external tunnels for guest access.</summary>
    public int GuestPort { get; init; } = DefaultGuestPortValue;

    /// <summary>Gets the GitHub CLI executable name or path.</summary>
    public string GitHubCliExecutable { get; init; } = "gh";

    /// <summary>Gets the Git executable name or path used to inspect host author defaults.</summary>
    public string GitExecutable { get; init; } = "git";

    /// <summary>Gets an optional explicit GitHub API token; when null, resolves from environment or <c>gh auth token</c>.</summary>
    public string? GitHubToken { get; init; }

    /// <summary>Gets the root folder where dependency packages and review workspaces are unpacked; defaults to the OS temp directory.</summary>
    public string? ScratchRootDirectory { get; init; }

    /// <summary>Gets a value indicating whether scratch workspaces are deleted once a review job completes.</summary>
    public bool DeleteScratchOnCompletion { get; init; } = true;

    /// <summary>Gets the maximum number of review jobs allowed to execute concurrently on this machine.</summary>
    public int MaxConcurrentReviews { get; init; } = DefaultMaxConcurrentReviewsValue;

    /// <summary>Gets a value indicating whether verified reviews publish automatically to GitHub without waiting for manual owner confirmation.</summary>
    public bool AutoPublishVerifiedReviews { get; init; } = true;

    /// <summary>Gets a value indicating whether the publisher may submit <c>APPROVE</c> verdicts to GitHub.</summary>
    public bool AllowApproveVerdict { get; init; }

    /// <summary>Gets the coding agent configuration.</summary>
    public AgentProfileOptions Agent { get; init; } = new();

    /// <summary>Gets the opt-in remote tunnel configuration.</summary>
    public TunnelOptions Tunnel { get; init; } = new();

    /// <summary>Gets the optional application-level GitHub OAuth configuration for guest identity verification.</summary>
    public GitHubOAuthOptions GitHubOAuth { get; init; } = new();

    /// <summary>Resolves the effective scratch root folder path.</summary>
    /// <returns>The absolute scratch root directory path.</returns>
    public string GetEffectiveScratchRoot() =>
        string.IsNullOrWhiteSpace(ScratchRootDirectory)
            ? Path.Combine(Path.GetTempPath(), "pull-request-reviewer-scratch")
            : Path.GetFullPath(ScratchRootDirectory);

    /// <summary>Resolves the local checkout folder for <paramref name="owner"/>/<paramref name="repository"/> when mapped and present on disk.</summary>
    /// <param name="owner">The repository owner.</param>
    /// <param name="repository">The repository name.</param>
    /// <returns>The existing local checkout folder path, or <see langword="null"/> when unmapped.</returns>
    public string? TryResolveLocalRepositoryPath(string owner, string repository)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repository))
        {
            return null;
        }

        var trimmedOwner = owner.Trim();
        var trimmedRepo = repository.Trim();
        return TryFindExactRepositoryPath($"{trimmedOwner}/{trimmedRepo}")
            ?? TryFindOwnerSubfolderPath(trimmedOwner, trimmedRepo);
    }

    /// <summary>Finds an explicit <c>owner/repo</c> checkout mapping when present on disk.</summary>
    /// <param name="fullSlug">Normalized <c>owner/repo</c> slug.</param>
    /// <returns>Existing directory path or <see langword="null"/>.</returns>
    private string? TryFindExactRepositoryPath(string fullSlug)
    {
        foreach (var mapping in LocalRepositoryLocations)
        {
            if (string.IsNullOrWhiteSpace(mapping.Target) || string.IsNullOrWhiteSpace(mapping.LocalPath))
            {
                continue;
            }

            if (!string.Equals(mapping.Target.Trim(), fullSlug, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var exactPath = Path.GetFullPath(mapping.LocalPath);
            return Directory.Exists(exactPath) ? exactPath : null;
        }

        return null;
    }

    /// <summary>Finds a repository subfolder inside a mapped owner root directory when present on disk.</summary>
    /// <param name="owner">Normalized owner login.</param>
    /// <param name="repository">Normalized repository name.</param>
    /// <returns>Existing directory path or <see langword="null"/>.</returns>
    private string? TryFindOwnerSubfolderPath(string owner, string repository)
    {
        foreach (var mapping in LocalRepositoryLocations)
        {
            if (string.IsNullOrWhiteSpace(mapping.Target) || string.IsNullOrWhiteSpace(mapping.LocalPath))
            {
                continue;
            }

            if (!string.Equals(mapping.Target.Trim(), owner, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var subPath = Path.GetFullPath(Path.Combine(mapping.LocalPath, repository));
            if (Directory.Exists(subPath))
            {
                return subPath;
            }
        }

        return null;
    }
}
