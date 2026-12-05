// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Catalog;

/// <summary>Verifies fast typeahead scoring and ranking on <see cref="RepositoryMatcher"/>.</summary>
public sealed class RepositoryMatcherTests
{
    /// <summary>Base UTC date used for deterministic push ordering in tests.</summary>
    private static readonly DateTimeOffset BasePushTime = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Sample indexed repositories used across ranking checks.</summary>
    private static readonly RepositoryEntry[] SampleRepos =
    [
        new(
            "glennawatson",
            "HyperPDFLibrary",
            "glennawatson/HyperPDFLibrary",
            RepositorySourceKind.Personal,
            "Managed PDF engine",
            "main",
            IsPrivate: false,
            "https://github.com/glennawatson/HyperPDFLibrary",
            BasePushTime),
        new(
            "glennawatson",
            "PullRequestReviewer",
            "glennawatson/PullRequestReviewer",
            RepositorySourceKind.Personal,
            "Local PR reviewer",
            "main",
            IsPrivate: false,
            "https://github.com/glennawatson/PullRequestReviewer",
            BasePushTime.AddDays(-1)),
        new(
            "reactiveui",
            "Primitives",
            "reactiveui/Primitives",
            RepositorySourceKind.Organisation,
            "Reactive signals",
            "main",
            IsPrivate: false,
            "https://github.com/reactiveui/Primitives",
            BasePushTime.AddDays(-2)),
        new(
            "reactiveui",
            "Refit",
            "reactiveui/Refit",
            RepositorySourceKind.Organisation,
            "Automatic type-safe REST library",
            "main",
            IsPrivate: false,
            "https://github.com/reactiveui/Refit",
            BasePushTime.AddDays(-3)),
    ];

    /// <summary>Verifies that camelCase initials such as <c>hpl</c> rank <c>HyperPDFLibrary</c> first.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Search_CamelCaseAcronym_MatchesExpectedRepositoryFirst()
    {
        var matches = RepositoryMatcher.Search(SampleRepos, "hpl");

        await Assert.That(matches.Count).IsGreaterThan(0);
        await Assert.That(matches[0].Name).IsEqualTo("HyperPDFLibrary");
    }

    /// <summary>Verifies that <c>owner/repo</c> split queries narrow to both owner and repository tokens.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Search_OwnerSlashPrefix_RanksMatchingOwnerAndRepoFirst()
    {
        var matches = RepositoryMatcher.Search(SampleRepos, "react/prim");

        await Assert.That(matches.Count).IsEqualTo(1);
        await Assert.That(matches[0].FullName).IsEqualTo("reactiveui/Primitives");
    }
}
