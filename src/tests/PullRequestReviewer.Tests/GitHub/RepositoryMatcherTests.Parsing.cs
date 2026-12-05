// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Tests.GitHub;

/// <summary>Parsing, scoring and validation tests for <see cref="RepositoryMatcher"/> and <see cref="PullRequestTarget"/>.</summary>
public sealed partial class RepositoryMatcherTests
{
    /// <summary>Longest valid owner or repository name.</summary>
    private const int MaxSegment = 100;

    /// <summary>Full name of the repository that only matches by name.</summary>
    private const string WidgetFullName = "zeta/Widget";

    /// <summary>Owner used for pull request targets.</summary>
    private const string TargetOwner = "owner";

    /// <summary>Pull request number used for the URL check.</summary>
    private const int TargetNumber = 3;

    /// <summary>Gets repositories that exercise every scoring rule.</summary>
    private static IReadOnlyList<GitHubRepository> ScoringRepos =>
    [
        new("HTTPServer", "acme/HTTPServer", new("acme"), null, false, null, null, null),
        new("my-tool2", "acme/my-tool2", new("acme"), "Builds widgets", false, null, null, null),
        new("Widget", WidgetFullName, new("zeta"), null, false, null, null, null),
        new(string.Empty, "acme/blank", new("acme"), null, false, null, null, null),
        new("fooBAR", "acme/fooBAR", new("acme"), null, false, null, null, null),
    ];

    /// <summary>Verifies inputs that are not a pull request are refused.</summary>
    /// <param name="input">Input text.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null)]
    [Arguments("  ")]
    [Arguments("https://example.com/a/b/pull/1")]
    [Arguments("https://github.com/a/b")]
    [Arguments("https://github.com/a/b/issues/1")]
    [Arguments("https://github.com/a/b/pull/x")]
    [Arguments("https://github.com/a/b/pull/0")]
    [Arguments("#1")]
    [Arguments("a/b#")]
    [Arguments("ab#1")]
    [Arguments("/b#1")]
    [Arguments("a/#1")]
    [Arguments("a/b#x")]
    [Arguments("a/b#0")]
    public async Task TryParsePullRequest_NotAPullRequest_ReturnsFalse(string? input)
    {
        await Assert.That(RepositoryMatcher.TryParsePullRequest(input, out var target)).IsFalse();
        await Assert.That(target).IsNull();
    }

    /// <summary>Verifies slugs need exactly two valid names.</summary>
    /// <param name="input">Input text.</param>
    /// <param name="expected">Whether it is valid.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null, false)]
    [Arguments("a/b/c", false)]
    [Arguments("-a/b", false)]
    [Arguments("a/.b", false)]
    [Arguments(" a/b ", true)]
    public async Task TryParseRepositorySlug_Shapes(string? input, bool expected) =>
        await Assert.That(RepositoryMatcher.TryParseRepositorySlug(input, out _, out _)).IsEqualTo(expected);

    /// <summary>Verifies each scoring rule finds the right repositories, in score order.</summary>
    /// <param name="query">Query.</param>
    /// <param name="expectedFirst">Expected first result.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("acme/HTTPServer", "acme/HTTPServer")]
    [Arguments("hs", "acme/HTTPServer")]
    [Arguments("mt", "acme/my-tool2")]
    [Arguments("zeta/", WidgetFullName)]
    [Arguments("tool", "acme/my-tool2")]
    [Arguments("widgets", "acme/my-tool2")]
    [Arguments("acme/my-tool2#4", "acme/my-tool2")]
    [Arguments("Widget#", WidgetFullName)]
    public async Task Search_ScoringRules_RankExpectedFirst(string query, string expectedFirst)
    {
        var results = RepositoryMatcher.Search(ScoringRepos, query);

        await Assert.That(results[0].FullName).IsEqualTo(expectedFirst);
    }

    /// <summary>Verifies a blank query lists everything sorted by name, the owner filter applies, a limit below one still returns one, and no match returns nothing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Search_EmptyQueryOwnerFilterAndLimit()
    {
        var exactThenDescription = RepositoryMatcher.Search(ScoringRepos, "widget");

        await Assert.That(exactThenDescription[0].FullName).IsEqualTo(WidgetFullName);
        await Assert.That(exactThenDescription[1].FullName).IsEqualTo("acme/my-tool2");
        await Assert.That(RepositoryMatcher.Search(ScoringRepos, "fb")[0].FullName).IsEqualTo("acme/fooBAR");
        await Assert.That(RepositoryMatcher.Search(ScoringRepos, "  ").Count).IsEqualTo(ScoringRepos.Count);
        await Assert.That(RepositoryMatcher.Search(ScoringRepos, null, " ZETA ")[0].FullName).IsEqualTo(WidgetFullName);
        await Assert.That(RepositoryMatcher.Search(ScoringRepos, "#tag")).IsEmpty();
        await Assert.That(RepositoryMatcher.Search(ScoringRepos, null, "acme", 0).Count).IsEqualTo(1);
        await Assert.That(RepositoryMatcher.Search(ScoringRepos, "q")).IsEmpty();
        await Assert.That(RepositoryMatcher.Search(ScoringRepos, "qq")).IsEmpty();
    }

    /// <summary>Verifies names are checked for length, leading dots or dashes, double dots and characters, and targets enforce them.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PullRequestTarget_ValidatesNames()
    {
        await Assert.That(PullRequestTarget.IsValidSegment(new('a', MaxSegment + 1))).IsFalse();
        await Assert.That(PullRequestTarget.IsValidSegment("a..b")).IsFalse();
        await Assert.That(PullRequestTarget.IsValidSegment("a b")).IsFalse();
        await Assert.That(PullRequestTarget.IsValidSegment("a_b.c-d")).IsTrue();
        await Assert.That(static () => new PullRequestTarget("bad owner", "repo", 1).EnsureValid()).Throws<ArgumentException>();
        await Assert.That(static () => new PullRequestTarget(TargetOwner, "bad repo", 1).EnsureValid()).Throws<ArgumentException>();
        await Assert.That(static () => new PullRequestTarget(TargetOwner, "repo", 0).EnsureValid()).Throws<ArgumentOutOfRangeException>();
        await Assert.That(new PullRequestTarget(TargetOwner, "repo", TargetNumber).HtmlUrl).IsEqualTo("https://github.com/owner/repo/pull/3");
    }
}
