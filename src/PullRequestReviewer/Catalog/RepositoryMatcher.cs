// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace PullRequestReviewer.Catalog;

/// <summary>Scores and ranks <see cref="RepositoryEntry"/> items for fast keyboard typeahead.</summary>
public static class RepositoryMatcher
{
    /// <summary>Default result count limit when omitted.</summary>
    private const int DefaultLimitValue = 25;

    /// <summary>Score assigned to an exact match.</summary>
    private const int ExactMatchScore = 1000;

    /// <summary>Base score assigned to a prefix match.</summary>
    private const int PrefixBaseScore = 850;

    /// <summary>Maximum length penalty subtracted from prefix matches.</summary>
    private const int MaxLengthPenalty = 100;

    /// <summary>Score assigned to boundary/camelCase acronym matches.</summary>
    private const int BoundaryInitialsScore = 720;

    /// <summary>Base score assigned to interior substring matches.</summary>
    private const int SubstringBaseScore = 550;

    /// <summary>Bonus added when an interior substring starts on a word boundary.</summary>
    private const int WordBoundaryBonus = 80;

    /// <summary>Position penalty multiplier for interior substring matches.</summary>
    private const int PositionPenaltyMultiplier = 3;

    /// <summary>Base score assigned to ordered subsequence matches.</summary>
    private const int SubsequenceBaseScore = 350;

    /// <summary>Floor score for subsequence matches.</summary>
    private const int SubsequenceMinScore = 100;

    /// <summary>Penalty per skipped character in subsequence matches.</summary>
    private const int GapPenaltyMultiplier = 12;

    /// <summary>Bonus applied when matching an explicit <c>owner/repo</c> query.</summary>
    private const int SplitQueryBonus = 250;

    /// <summary>Bonus applied when matching the short repository name directly.</summary>
    private const int NameMatchBonus = 150;

    /// <summary>Score assigned when only the repository description matches.</summary>
    private const int DescriptionMatchScore = 60;

    /// <summary>Default score for an empty owner or repo half in <c>owner/</c> queries.</summary>
    private const int WildcardHalfScore = 100;

    /// <summary>Divisor applied to the owner score in <c>owner/repo</c> queries.</summary>
    private const int OwnerScoreDivisor = 2;

    /// <summary>Minimum query length for acronym matching.</summary>
    private const int MinInitialsLength = 2;

    /// <summary>Maximum stack buffer capacity for extracted word-boundary initials.</summary>
    private const int MaxInitialsCapacity = 32;

    /// <summary>Gets the default result count limit when omitted.</summary>
    public static int DefaultLimit => DefaultLimitValue;

    /// <summary>Filters and ranks <paramref name="repositories"/> using the default limit.</summary>
    /// <param name="repositories">The indexed repositories to search.</param>
    /// <param name="query">The user's typeahead text.</param>
    /// <returns>The highest-scoring repositories in descending relevance order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IReadOnlyList<RepositoryEntry> Search(IReadOnlyList<RepositoryEntry> repositories, string? query) =>
        Search(repositories, query, null, DefaultLimitValue);

    /// <summary>Filters and ranks <paramref name="repositories"/> for a user query.</summary>
    /// <param name="repositories">The indexed repositories to search.</param>
    /// <param name="query">The user's typeahead text (supports prefixes, <c>owner/repo</c>, camelCase acronyms and substrings).</param>
    /// <param name="ownerFilter">An optional exact owner login filter.</param>
    /// <param name="limit">The maximum number of results to return.</param>
    /// <returns>The highest-scoring repositories in descending relevance order.</returns>
    public static IReadOnlyList<RepositoryEntry> Search(
        IReadOnlyList<RepositoryEntry> repositories,
        string? query,
        string? ownerFilter,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(repositories);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var trimmedQuery = TrimPullSuffix(query.AsSpan().Trim());
        var normalizedOwner = string.IsNullOrWhiteSpace(ownerFilter) ? null : ownerFilter.Trim();

        return trimmedQuery.IsEmpty
            ? CollectRecent(repositories, normalizedOwner, limit)
            : CollectScored(repositories, trimmedQuery, normalizedOwner, limit);
    }

    /// <summary>Computes a relevance score for <paramref name="entry"/> against <paramref name="query"/>, or 0 when unmatched.</summary>
    /// <param name="entry">The candidate repository.</param>
    /// <param name="query">The trimmed search query.</param>
    /// <returns>A positive score when matched; otherwise, 0.</returns>
    public static int ScoreEntry(RepositoryEntry entry, ReadOnlySpan<char> query)
    {
        ArgumentNullException.ThrowIfNull(entry);

        query = query.Trim();
        if (query.IsEmpty)
        {
            return 1;
        }

        var slashIndex = query.IndexOf('/');
        if (slashIndex >= 0)
        {
            return ScoreOwnerAndRepo(entry, query[..slashIndex].Trim(), query[(slashIndex + 1)..].Trim());
        }

        var nameScore = ScoreToken(entry.Name.AsSpan(), query);
        if (nameScore > 0)
        {
            return nameScore + NameMatchBonus;
        }

        var fullScore = ScoreToken(entry.FullName.AsSpan(), query);
        if (fullScore > 0)
        {
            return fullScore;
        }

        var matchesDescription = !string.IsNullOrEmpty(entry.Description)
            && entry.Description.AsSpan().Contains(query, StringComparison.OrdinalIgnoreCase);
        return matchesDescription ? DescriptionMatchScore : 0;
    }

    /// <summary>Strips an inline <c>#123</c> pull request suffix from a repository query.</summary>
    /// <param name="query">Input query value.</param>
    /// <returns>Computed result value.</returns>
    private static ReadOnlySpan<char> TrimPullSuffix(ReadOnlySpan<char> query)
    {
        var hashIndex = query.IndexOf('#');
        return hashIndex >= 0 ? query[..hashIndex].Trim() : query;
    }

    /// <summary>Returns repositories sorted by push recency when the search text is empty.</summary>
    /// <param name="repositories">Input repositories value.</param>
    /// <param name="ownerFilter">Input owner filter value.</param>
    /// <param name="limit">Input limit value.</param>
    /// <returns>Computed result value.</returns>
    private static List<RepositoryEntry> CollectRecent(
        IReadOnlyList<RepositoryEntry> repositories,
        string? ownerFilter,
        int limit)
    {
        var results = new List<RepositoryEntry>(Math.Min(limit, repositories.Count));
        foreach (var entry in repositories)
        {
            if (MatchesOwnerFilter(entry, ownerFilter))
            {
                results.Add(entry);
            }
        }

        results.Sort(CompareByRecencyThenName);
        if (results.Count > limit)
        {
            results.RemoveRange(limit, results.Count - limit);
        }

        return results;
    }

    /// <summary>Scores, sorts and caps matching repositories for a non-empty query.</summary>
    /// <param name="repositories">Input repositories value.</param>
    /// <param name="query">Input query value.</param>
    /// <param name="ownerFilter">Input owner filter value.</param>
    /// <param name="limit">Input limit value.</param>
    /// <returns>Computed result value.</returns>
    private static RepositoryEntry[] CollectScored(
        IReadOnlyList<RepositoryEntry> repositories,
        ReadOnlySpan<char> query,
        string? ownerFilter,
        int limit)
    {
        var scored = new List<(RepositoryEntry Entry, int Score)>();
        foreach (var entry in repositories)
        {
            if (!MatchesOwnerFilter(entry, ownerFilter))
            {
                continue;
            }

            var score = ScoreEntry(entry, query);
            if (score > 0)
            {
                scored.Add((entry, score));
            }
        }

        scored.Sort(static (left, right) =>
        {
            var cmp = right.Score.CompareTo(left.Score);
            return cmp != 0 ? cmp : CompareByRecencyThenName(left.Entry, right.Entry);
        });

        var count = Math.Min(limit, scored.Count);
        var results = new RepositoryEntry[count];
        for (var i = 0; i < count; i++)
        {
            results[i] = scored[i].Entry;
        }

        return results;
    }

    /// <summary>Checks whether <paramref name="entry"/> satisfies the optional owner filter.</summary>
    /// <param name="entry">Input entry value.</param>
    /// <param name="ownerFilter">Input owner filter value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool MatchesOwnerFilter(RepositoryEntry entry, string? ownerFilter) =>
        ownerFilter is null || string.Equals(entry.Owner, ownerFilter, StringComparison.OrdinalIgnoreCase);

    /// <summary>Scores an explicit <c>owner/repo</c> split query.</summary>
    /// <param name="entry">Input entry value.</param>
    /// <param name="ownerQuery">Input owner query value.</param>
    /// <param name="repoQuery">Input repo query value.</param>
    /// <returns>Computed result value.</returns>
    private static int ScoreOwnerAndRepo(RepositoryEntry entry, ReadOnlySpan<char> ownerQuery, ReadOnlySpan<char> repoQuery)
    {
        var ownerScore = ownerQuery.IsEmpty ? WildcardHalfScore : ScoreToken(entry.Owner.AsSpan(), ownerQuery);
        if (ownerScore == 0)
        {
            return 0;
        }

        var repoScore = repoQuery.IsEmpty ? WildcardHalfScore : ScoreToken(entry.Name.AsSpan(), repoQuery);
        return repoScore == 0
            ? 0
            : (ownerScore / OwnerScoreDivisor) + repoScore + SplitQueryBonus;
    }

    /// <summary>Scores a single candidate token against a non-empty query slice.</summary>
    /// <param name="candidate">Input candidate value.</param>
    /// <param name="query">Input query value.</param>
    /// <returns>Computed result value.</returns>
    private static int ScoreToken(ReadOnlySpan<char> candidate, ReadOnlySpan<char> query)
    {
        if (candidate.Equals(query, StringComparison.OrdinalIgnoreCase))
        {
            return ExactMatchScore;
        }

        if (candidate.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return PrefixBaseScore - Math.Min(MaxLengthPenalty, candidate.Length - query.Length);
        }

        if (MatchesBoundaryInitials(candidate, query))
        {
            return BoundaryInitialsScore;
        }

        var index = candidate.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
        {
            var boundaryBonus = index > 0 && IsWordBoundary(candidate, index) ? WordBoundaryBonus : 0;
            return SubstringBaseScore + boundaryBonus - Math.Min(WordBoundaryBonus, index * PositionPenaltyMultiplier);
        }

        return MatchesSubsequence(candidate, query, out var gaps)
            ? Math.Max(SubsequenceMinScore, SubsequenceBaseScore - (gaps * GapPenaltyMultiplier))
            : 0;
    }

    /// <summary>Checks whether <paramref name="query"/> matches the word-boundary initials of <paramref name="candidate"/>.</summary>
    /// <param name="candidate">Input candidate value.</param>
    /// <param name="query">Input query value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool MatchesBoundaryInitials(ReadOnlySpan<char> candidate, ReadOnlySpan<char> query)
    {
        if (query.Length < MinInitialsLength || query.Length > candidate.Length)
        {
            return false;
        }

        Span<char> initials = stackalloc char[Math.Min(MaxInitialsCapacity, candidate.Length)];
        var count = ExtractInitials(candidate, initials);
        if (count < query.Length)
        {
            return false;
        }

        for (var i = 0; i < query.Length; i++)
        {
            if (initials[i] != char.ToLowerInvariant(query[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Extracts lower-cased word-boundary initials from <paramref name="candidate"/>.</summary>
    /// <param name="candidate">Input candidate value.</param>
    /// <param name="destination">Input destination value.</param>
    /// <returns>Computed result value.</returns>
    private static int ExtractInitials(ReadOnlySpan<char> candidate, Span<char> destination)
    {
        var count = 0;
        for (var i = 0; i < candidate.Length && count < destination.Length; i++)
        {
            if ((i != 0 && !IsWordBoundary(candidate, i)) || !char.IsAsciiLetterOrDigit(candidate[i]))
            {
                continue;
            }

            destination[count] = char.ToLowerInvariant(candidate[i]);
            count++;
        }

        return count;
    }

    /// <summary>Determines whether character index <paramref name="index"/> begins a new word or camelCase hump.</summary>
    /// <param name="text">Input text value.</param>
    /// <param name="index">Input index value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool IsWordBoundary(ReadOnlySpan<char> text, int index)
    {
        if ((uint)index >= (uint)text.Length)
        {
            return false;
        }

        if (index == 0)
        {
            return true;
        }

        var previous = text[index - 1];
        if (IsSeparatorChar(previous))
        {
            return true;
        }

        return char.IsUpper(text[index]) && IsCamelTransition(text, index, previous);
    }

    /// <summary>Checks whether <paramref name="ch"/> separates repository slug words.</summary>
    /// <param name="ch">Character under test.</param>
    /// <returns><see langword="true"/> when separator; otherwise, <see langword="false"/>.</returns>
    private static bool IsSeparatorChar(char ch) => ch is '-' or '_' or '.' or '/';

    /// <summary>Checks whether an uppercase character at <paramref name="index"/> begins a camelCase or acronym word.</summary>
    /// <param name="text">Full token span.</param>
    /// <param name="index">Current uppercase index.</param>
    /// <param name="previous">Preceding character.</param>
    /// <returns><see langword="true"/> when word transition; otherwise, <see langword="false"/>.</returns>
    private static bool IsCamelTransition(ReadOnlySpan<char> text, int index, char previous) =>
        !char.IsUpper(previous) || (index + 1 < text.Length && char.IsLower(text[index + 1]));

    /// <summary>Checks whether every character of <paramref name="query"/> appears in order within <paramref name="candidate"/>.</summary>
    /// <param name="candidate">Input candidate value.</param>
    /// <param name="query">Input query value.</param>
    /// <param name="gaps">Input gaps value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool MatchesSubsequence(ReadOnlySpan<char> candidate, ReadOnlySpan<char> query, out int gaps)
    {
        gaps = 0;
        var queryIndex = 0;
        var lastMatch = -1;

        for (var candidateIndex = 0; candidateIndex < candidate.Length && queryIndex < query.Length; candidateIndex++)
        {
            if (char.ToLowerInvariant(candidate[candidateIndex]) != char.ToLowerInvariant(query[queryIndex]))
            {
                continue;
            }

            if (lastMatch >= 0)
            {
                gaps += candidateIndex - lastMatch - 1;
            }

            lastMatch = candidateIndex;
            queryIndex++;
        }

        return queryIndex == query.Length;
    }

    /// <summary>Orders repositories by newest push timestamp descending, then full name alphabetically.</summary>
    /// <param name="left">Input left value.</param>
    /// <param name="right">Input right value.</param>
    /// <returns>Computed result value.</returns>
    private static int CompareByRecencyThenName(RepositoryEntry left, RepositoryEntry right)
    {
        if (left.PushedAt.HasValue && right.PushedAt.HasValue)
        {
            var timeCmp = right.PushedAt.Value.CompareTo(left.PushedAt.Value);
            if (timeCmp != 0)
            {
                return timeCmp;
            }
        }
        else if (left.PushedAt.HasValue)
        {
            return -1;
        }
        else if (right.PushedAt.HasValue)
        {
            return 1;
        }

        return string.Compare(left.FullName, right.FullName, StringComparison.OrdinalIgnoreCase);
    }
}
