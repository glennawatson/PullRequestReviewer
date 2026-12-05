// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PullRequestReviewer.Configuration;

/// <summary>Validates GitHub owner, repository and pull request identifiers against the configured allow-list.</summary>
[DebuggerDisplay("AllowedSourcePolicy: Sources={ConfiguredSources.Count}")]
public sealed class AllowedSourcePolicy
{
    /// <summary>The maximum length permitted for a GitHub login or repository name.</summary>
    private const int MaxSlugLength = 100;

    /// <summary>The minimum URL path segments for an owner/repo GitHub link.</summary>
    private const int MinRepoUrlSegments = 2;

    /// <summary>The minimum URL path segments for a GitHub pull request link.</summary>
    private const int MinPullUrlSegments = 4;

    /// <summary>The URL segment index holding the literal <c>pull</c> keyword.</summary>
    private const int PullKeywordSegmentIndex = 2;

    /// <summary>The URL segment index holding the pull request number.</summary>
    private const int PullNumberSegmentIndex = 3;

    /// <summary>Case-insensitive lookup of configured owner logins and their source kinds.</summary>
    private readonly Dictionary<string, RepositorySourceKind> _owners;

    /// <summary>Configured sources preserved in declaration order.</summary>
    private readonly List<(string Login, RepositorySourceKind Kind)> _orderedSources;

    /// <summary>Initializes a new instance of the <see cref="AllowedSourcePolicy"/> class.</summary>
    /// <param name="options">The reviewer configuration containing allowed organisations and personal accounts.</param>
    public AllowedSourcePolicy(ReviewerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var owners = new Dictionary<string, RepositorySourceKind>(StringComparer.OrdinalIgnoreCase);
        _owners = owners;
        _orderedSources = [];

        foreach (var organisation in options.AllowedOrganisations)
        {
            AddSource(organisation, RepositorySourceKind.Organisation);
        }

        foreach (var personalOwner in options.AllowedPersonalOwners)
        {
            AddSource(personalOwner, RepositorySourceKind.Personal);
        }
    }

    /// <summary>Gets the configured owner logins and their source kinds in declaration order.</summary>
    public IReadOnlyList<(string Login, RepositorySourceKind Kind)> ConfiguredSources => _orderedSources;

    /// <summary>Checks whether <paramref name="identifier"/> is a safe GitHub owner or repository token.</summary>
    /// <param name="identifier">The candidate owner or repository name.</param>
    /// <returns><see langword="true"/> when valid; otherwise, <see langword="false"/>.</returns>
    public static bool IsValidGitHubSlug([NotNullWhen(true)] string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier) || identifier.Length > MaxSlugLength || identifier is "." or "..")
        {
            return false;
        }

        foreach (var ch in identifier)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Parses quick-entry forms such as <c>owner/repo#42</c>, <c>owner/repo</c>, or a GitHub pull request URL.</summary>
    /// <param name="input">The raw user text.</param>
    /// <param name="parsed">The extracted owner, repository and optional pull request number.</param>
    /// <returns><see langword="true"/> when <paramref name="input"/> denotes a valid reference; otherwise, <see langword="false"/>.</returns>
    public static bool TryParseInput(string? input, [NotNullWhen(true)] out ParsedPullRequestInput? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.AsSpan().Trim();
        return TryParseGitHubUrl(trimmed, out parsed) || TryParseShorthand(trimmed, out parsed);
    }

    /// <summary>Checks whether <paramref name="owner"/> is in the configured organisations or personal owners.</summary>
    /// <param name="owner">The GitHub owner login.</param>
    /// <returns><see langword="true"/> when allowed; otherwise, <see langword="false"/>.</returns>
    public bool IsOwnerAllowed(string? owner) =>
        !string.IsNullOrWhiteSpace(owner) && _owners.ContainsKey(owner.Trim());

    /// <summary>Tries to get the configured source kind for <paramref name="owner"/>.</summary>
    /// <param name="owner">The GitHub owner login.</param>
    /// <param name="kind">The matching source kind.</param>
    /// <returns><see langword="true"/> when configured; otherwise, <see langword="false"/>.</returns>
    public bool TryGetSourceKind(string owner, out RepositorySourceKind kind)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return _owners.TryGetValue(owner.Trim(), out kind);
    }

    /// <summary>Validates that <paramref name="owner"/> and <paramref name="repository"/> are well-formed and permitted.</summary>
    /// <param name="owner">The GitHub owner login.</param>
    /// <param name="repository">The GitHub repository name.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="owner"/> or <paramref name="repository"/> has invalid characters.</exception>
    /// <exception cref="UnauthorizedRepositoryException">Thrown when <paramref name="owner"/> is not in the configured allow-list.</exception>
    public void EnsureRepositoryAllowed(string owner, string repository)
    {
        if (!IsValidGitHubSlug(owner))
        {
            throw new ArgumentException("The repository owner is not a valid GitHub identifier.", nameof(owner));
        }

        if (!IsValidGitHubSlug(repository))
        {
            throw new ArgumentException("The repository name is not a valid GitHub identifier.", nameof(repository));
        }

        if (!IsOwnerAllowed(owner))
        {
            throw new UnauthorizedRepositoryException(
                $"Repository owner '{owner}' is not in the configured organisations or personal accounts.");
        }
    }

    /// <summary>Parses a full <c>https://github.com/owner/repo/pull/123</c> URL.</summary>
    /// <param name="text">Input text value.</param>
    /// <param name="parsed">Input parsed value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseGitHubUrl(ReadOnlySpan<char> text, [NotNullWhen(true)] out ParsedPullRequestInput? parsed)
    {
        parsed = null;
        if (!Uri.TryCreate(text.ToString(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < MinRepoUrlSegments || !IsValidGitHubSlug(segments[0]) || !IsValidGitHubSlug(segments[1]))
        {
            return false;
        }

        int? pullNumber = null;
        if (segments.Length >= MinPullUrlSegments
            && string.Equals(segments[PullKeywordSegmentIndex], "pull", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(segments[PullNumberSegmentIndex], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number > 0)
        {
            pullNumber = number;
        }

        parsed = new(segments[0], segments[1], pullNumber);
        return true;
    }

    /// <summary>Parses <c>owner/repo</c> or <c>owner/repo#123</c> shorthand text.</summary>
    /// <param name="span">Input span value.</param>
    /// <param name="parsed">Input parsed value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseShorthand(ReadOnlySpan<char> span, [NotNullWhen(true)] out ParsedPullRequestInput? parsed)
    {
        parsed = null;
        int? hashPullNumber = null;
        var hashIndex = span.IndexOf('#');
        if (hashIndex >= 0)
        {
            var numberSlice = span[(hashIndex + 1)..].Trim();
            if (!int.TryParse(numberSlice, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedNumber) || parsedNumber <= 0)
            {
                return false;
            }

            hashPullNumber = parsedNumber;
            span = span[..hashIndex].Trim();
        }

        var slashIndex = span.IndexOf('/');
        if (slashIndex <= 0 || slashIndex >= span.Length - 1)
        {
            return false;
        }

        var ownerPart = span[..slashIndex].ToString();
        var repoPart = span[(slashIndex + 1)..].ToString();
        if (!IsValidGitHubSlug(ownerPart) || !IsValidGitHubSlug(repoPart))
        {
            return false;
        }

        parsed = new(ownerPart, repoPart, hashPullNumber);
        return true;
    }

    /// <summary>Registers a single configured GitHub login in the allow-list.</summary>
    /// <param name="rawLogin">Input raw login value.</param>
    /// <param name="kind">Input kind value.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="rawLogin"/> contains invalid slug characters.</exception>
    private void AddSource(string rawLogin, RepositorySourceKind kind)
    {
        if (string.IsNullOrWhiteSpace(rawLogin))
        {
            return;
        }

        var trimmed = rawLogin.Trim();
        if (!IsValidGitHubSlug(trimmed))
        {
            throw new ArgumentException($"Configured GitHub source '{trimmed}' is not a valid GitHub login.", nameof(rawLogin));
        }

        if (_owners.TryAdd(trimmed, kind))
        {
            _orderedSources.Add((trimmed, kind));
        }
    }
}
