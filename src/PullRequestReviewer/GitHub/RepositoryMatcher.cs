// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using PullRequestReviewer.Execution;

namespace PullRequestReviewer.GitHub;

/// <summary>Static helpers for fast repository typeahead scoring and parsing <c>owner/repo#number</c> or GitHub PR URLs.</summary>
public static class RepositoryMatcher
{
    /// <summary>Maximum matches returned when no explicit limit is specified.</summary>
    private const int DefaultLimit = 30;

    /// <summary>Minimum path segments in a GitHub pull request URL (<c>/owner/repo/pull/number</c>).</summary>
    private const int MinPullRequestUrlSegments = 4;

    /// <summary>Segment index of the literal <c>pull</c> keyword in a GitHub PR URL.</summary>
    private const int PullKeywordSegmentIndex = 2;

    /// <summary>Segment index of the pull request number in a GitHub PR URL.</summary>
    private const int PullNumberSegmentIndex = 3;

    /// <summary>Bonus points granted when a repository has a mapped local checkout path.</summary>
    private const int LocalPathBonus = 15;

    /// <summary>Base score when the search query is empty.</summary>
    private const int EmptyQueryScore = 50;

    /// <summary>Score for an exact repository name or <c>owner/repo</c> match.</summary>
    private const int ExactMatchScore = 1000;

    /// <summary>Score when the repository name starts with the query.</summary>
    private const int NamePrefixScore = 800;

    /// <summary>Score when camelCase or separator initials match the query.</summary>
    private const int InitialsMatchScore = 700;

    /// <summary>Score when <c>owner/repo</c> starts with the query.</summary>
    private const int FullNamePrefixScore = 600;

    /// <summary>Score when the repository name or full name contains the query.</summary>
    private const int SubstringScore = 400;

    /// <summary>Score when only the repository description contains the query.</summary>
    private const int DescriptionScore = 150;

    /// <summary>Initial <see cref="StringBuilder"/> capacity for extracted initials.</summary>
    private const int InitialsBuilderCapacity = 12;

    /// <summary>Ranks <paramref name="repositories"/> against <paramref name="query"/> using the default result limit.</summary>
    /// <param name="repositories">Indexed repositories.</param>
    /// <param name="query">User search text.</param>
    /// <returns>Ranked matching repositories.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IReadOnlyList<GitHubRepository> Search(
        IReadOnlyList<GitHubRepository> repositories,
        string? query) =>
        Search(repositories, query, ownerFilter: null, DefaultLimit);

    /// <summary>Ranks <paramref name="repositories"/> against <paramref name="query"/> and optional <paramref name="ownerFilter"/>.</summary>
    /// <param name="repositories">Indexed repositories.</param>
    /// <param name="query">User search text.</param>
    /// <param name="ownerFilter">Optional owner filter.</param>
    /// <returns>Ranked matching repositories.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IReadOnlyList<GitHubRepository> Search(
        IReadOnlyList<GitHubRepository> repositories,
        string? query,
        string? ownerFilter) =>
        Search(repositories, query, ownerFilter, DefaultLimit);

    /// <summary>Ranks <paramref name="repositories"/> against <paramref name="query"/> and optional <paramref name="ownerFilter"/>.</summary>
    /// <param name="repositories">Indexed repositories.</param>
    /// <param name="query">User search text.</param>
    /// <param name="ownerFilter">Optional owner filter.</param>
    /// <param name="limit">Maximum results to return.</param>
    /// <returns>Ranked matching repositories.</returns>
    public static IReadOnlyList<GitHubRepository> Search(
        IReadOnlyList<GitHubRepository> repositories,
        string? query,
        string? ownerFilter,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(repositories);
        var maxResults = Math.Max(1, limit);
        var trimmedQuery = ExtractRepositoryTerm(query);

        var scored = new List<(GitHubRepository Repo, int Score)>();
        foreach (var repo in repositories)
        {
            if (!string.IsNullOrWhiteSpace(ownerFilter)
                && !string.Equals(repo.Owner.Login, ownerFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var score = ScoreRepository(repo, trimmedQuery);
            if (score <= 0)
            {
                continue;
            }

            scored.Add((repo, score));
        }

        scored.Sort(static (a, b) =>
        {
            var cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : string.Compare(a.Repo.FullName, b.Repo.FullName, StringComparison.OrdinalIgnoreCase);
        });

        var count = Math.Min(maxResults, scored.Count);
        var results = new GitHubRepository[count];
        for (var i = 0; i < count; i++)
        {
            results[i] = scored[i].Repo;
        }

        return results;
    }

    /// <summary>Tries to parse <c>owner/repo#42</c> or a <c>https://github.com/owner/repo/pull/42</c> URL into a <see cref="PullRequestTarget"/>.</summary>
    /// <param name="input">Raw user input.</param>
    /// <param name="target">Parsed pull request target when matched.</param>
    /// <returns><see langword="true"/> when <paramref name="input"/> specifies a concrete pull request; otherwise <see langword="false"/>.</returns>
    public static bool TryParsePullRequest(string? input, [NotNullWhen(true)] out PullRequestTarget? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        return TryParsePullRequestUri(trimmed, out target) || TryParseShorthand(trimmed, out target);
    }

    /// <summary>Parses an <c>owner/repo</c> slug with valid GitHub identifiers.</summary>
    /// <param name="input">Raw slug.</param>
    /// <param name="owner">Owner when valid.</param>
    /// <param name="repo">Repository when valid.</param>
    /// <returns><see langword="true"/> for a valid slug.</returns>
    public static bool TryParseRepositorySlug(string? input, [NotNullWhen(true)] out string? owner, [NotNullWhen(true)] out string? repo)
    {
        owner = null;
        repo = null;
        const int slugSegments = 2;
        var parts = input?.Trim().Split('/');
        if (parts is not { Length: slugSegments }
            || !PullRequestTarget.IsValidSegment(parts[0])
            || !PullRequestTarget.IsValidSegment(parts[1]))
        {
            return false;
        }

        owner = parts[0];
        repo = parts[1];
        return true;
    }

    /// <summary>Parses a <c>https://github.com/owner/repo/pull/42</c> URL.</summary>
    /// <param name="trimmed">Trimmed input text.</param>
    /// <param name="target">Parsed target when valid.</param>
    /// <returns><see langword="true"/> when matched.</returns>
    private static bool TryParsePullRequestUri(string trimmed, [NotNullWhen(true)] out PullRequestTarget? target)
    {
        target = null;

        if (!WebUriParser.TryParse(trimmed, out var uri)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < MinPullRequestUrlSegments
            || !PullRequestTarget.IsValidSegment(parts[0])
            || !PullRequestTarget.IsValidSegment(parts[1])
            || !string.Equals(parts[PullKeywordSegmentIndex], "pull", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(parts[PullNumberSegmentIndex], NumberStyles.None, CultureInfo.InvariantCulture, out var urlNumber)
            || urlNumber <= 0)
        {
            return false;
        }

        target = new(parts[0], parts[1], urlNumber);
        return true;
    }

    /// <summary>Parses an <c>owner/repo#42</c> shorthand string.</summary>
    /// <param name="trimmed">Trimmed input text.</param>
    /// <param name="target">Parsed target when valid.</param>
    /// <returns><see langword="true"/> when matched.</returns>
    private static bool TryParseShorthand(string trimmed, [NotNullWhen(true)] out PullRequestTarget? target)
    {
        target = null;
        var hashIdx = trimmed.IndexOf('#', StringComparison.Ordinal);
        if (hashIdx <= 0 || hashIdx >= trimmed.Length - 1)
        {
            return false;
        }

        var slug = trimmed[..hashIdx];
        var slashIdx = slug.IndexOf('/', StringComparison.Ordinal);
        if (slashIdx <= 0 || slashIdx >= slug.Length - 1)
        {
            return false;
        }

        var owner = slug[..slashIdx].Trim();
        var repo = slug[(slashIdx + 1)..].Trim();
        if (!PullRequestTarget.IsValidSegment(owner)
            || !PullRequestTarget.IsValidSegment(repo)
            || !int.TryParse(trimmed[(hashIdx + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var pullNumber)
            || pullNumber <= 0)
        {
            return false;
        }

        target = new(owner, repo, pullNumber);
        return true;
    }

    /// <summary>Scores a single repository against <paramref name="query"/>.</summary>
    /// <param name="repo">Candidate repository.</param>
    /// <param name="query">Normalized search term.</param>
    /// <returns>Positive score on match; zero otherwise.</returns>
    private static int ScoreRepository(GitHubRepository repo, string query)
    {
        var baseScore = ComputeBaseMatchScore(repo, query);
        if (baseScore == 0)
        {
            return 0;
        }

        return baseScore + (string.IsNullOrWhiteSpace(repo.LocalPath) ? 0 : LocalPathBonus);
    }

    /// <summary>Computes the base text match score without local path bonuses.</summary>
    /// <param name="repo">Candidate repository.</param>
    /// <param name="query">Normalized search term.</param>
    /// <returns>Base score, or zero when unmatched.</returns>
    private static int ComputeBaseMatchScore(GitHubRepository repo, string query)
    {
        if (query.Length == 0)
        {
            return EmptyQueryScore;
        }

        if (string.Equals(repo.Name, query, StringComparison.OrdinalIgnoreCase)
            || string.Equals(repo.FullName, query, StringComparison.OrdinalIgnoreCase))
        {
            return ExactMatchScore;
        }

        if (repo.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return NamePrefixScore;
        }

        if (MatchesInitials(repo.Name, query))
        {
            return InitialsMatchScore;
        }

        return repo.FullName.StartsWith(query, StringComparison.OrdinalIgnoreCase)
            ? FullNamePrefixScore
            : ScoreSubstringMatch(repo, query);
    }

    /// <summary>Scores substring matches against repository name, full name, or description.</summary>
    /// <param name="repo">Candidate repository.</param>
    /// <param name="query">Normalized search term.</param>
    /// <returns>Substring match score or zero.</returns>
    private static int ScoreSubstringMatch(GitHubRepository repo, string query)
    {
        var descriptionScore = repo.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
            ? DescriptionScore
            : 0;

        var matchesName = repo.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || repo.FullName.Contains(query, StringComparison.OrdinalIgnoreCase);

        return matchesName ? SubstringScore : descriptionScore;
    }

    /// <summary>Checks whether <paramref name="query"/> matches the camelCase or separator initials of <paramref name="name"/>.</summary>
    /// <param name="name">Repository name.</param>
    /// <param name="query">Typed initials such as <c>hpl</c>.</param>
    /// <returns><see langword="true"/> when initials match.</returns>
    private static bool MatchesInitials(string name, string query)
    {
        if (query.Length < 2 || name.Length == 0)
        {
            return false;
        }

        var initials = new StringBuilder(InitialsBuilderCapacity);
        for (var i = 0; i < name.Length; i++)
        {
            if (IsWordInitial(name, i))
            {
                _ = initials.Append(char.ToLowerInvariant(name[i]));
            }
        }

        return initials.ToString().StartsWith(query.ToLowerInvariant(), StringComparison.Ordinal);
    }

    /// <summary>Determines whether character <paramref name="index"/> begins a word or acronym in <paramref name="name"/>.</summary>
    /// <param name="name">Repository name.</param>
    /// <param name="index">Character index.</param>
    /// <returns><see langword="true"/> when the character starts a word.</returns>
    private static bool IsWordInitial(string name, int index)
    {
        var ch = name[index];
        if (!char.IsLetterOrDigit(ch))
        {
            return false;
        }

        if (index == 0 || !char.IsLetterOrDigit(name[index - 1]))
        {
            return true;
        }

        if (!char.IsUpper(ch))
        {
            return false;
        }

        return !char.IsUpper(name[index - 1])
            || (index + 1 < name.Length && char.IsLower(name[index + 1]));
    }

    /// <summary>Strips a trailing <c>#PR</c> suffix so typing <c>owner/repo#42</c> still highlights <c>owner/repo</c>.</summary>
    /// <param name="rawQuery">Raw user query.</param>
    /// <returns>Trimmed repository term.</returns>
    private static string ExtractRepositoryTerm(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return string.Empty;
        }

        if (TryParsePullRequest(rawQuery, out var parsed))
        {
            return parsed.RepoSlug;
        }

        var trimmed = rawQuery.Trim();
        var hash = trimmed.IndexOf('#', StringComparison.Ordinal);
        return hash > 0 ? trimmed[..hash].Trim() : trimmed;
    }
}
