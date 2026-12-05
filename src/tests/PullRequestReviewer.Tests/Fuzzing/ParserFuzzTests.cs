// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using CsCheck;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests for the parsers that read text a user types or a CLI prints.</summary>
[DebuggerDisplay("ParserFuzzTests")]
public sealed class ParserFuzzTests
{
    /// <summary>Verifies any text either parses to a valid pull request or is refused, and never throws.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryParsePullRequest_AnyText_ParsesOnlyValidTargets() =>
        await Assert.That(static () => FuzzInputs.Text.Sample(static text =>
            !RepositoryMatcher.TryParsePullRequest(text, out var target)
            || (PullRequestTarget.IsValidSegment(target.Owner) && PullRequestTarget.IsValidSegment(target.Repository) && target.PullNumber > 0))).ThrowsNothing();

    /// <summary>Verifies a GitHub pull request URL built from text in its path parses only when the owner and repository are valid names.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryParsePullRequest_UrlWithAnyPath_ParsesOnlyValidTargets() =>
        await Assert.That(static () => Gen.Select(FuzzInputs.Text, FuzzInputs.Text).Sample(static (owner, repo) =>
            !RepositoryMatcher.TryParsePullRequest($"https://github.com/{owner}/{repo}/pull/7", out var target)
            || (PullRequestTarget.IsValidSegment(target.Owner) && PullRequestTarget.IsValidSegment(target.Repository)))).ThrowsNothing();

    /// <summary>Verifies every valid shorthand and URL parses back to the same pull request.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryParsePullRequest_ValidTarget_RoundTrips() =>
        await Assert.That(static () => Gen.Select(FuzzInputs.GitHubName, FuzzInputs.GitHubName, Gen.Int[1, int.MaxValue]).Sample(static (owner, repo, number) =>
        {
            var expected = new PullRequestTarget(owner, repo, number);
            return RepositoryMatcher.TryParsePullRequest($" {owner}/{repo}#{number} ", out var shorthand)
                && shorthand == expected
                && RepositoryMatcher.TryParsePullRequest(expected.HtmlUrl, out var url)
                && url == expected;
        })).ThrowsNothing();

    /// <summary>Verifies a repository slug parses only into two valid names.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryParseRepositorySlug_AnyText_ParsesOnlyValidNames() =>
        await Assert.That(static () => FuzzInputs.Text.Sample(static text =>
            !RepositoryMatcher.TryParseRepositorySlug(text, out var owner, out var repo)
            || (PullRequestTarget.IsValidSegment(owner) && PullRequestTarget.IsValidSegment(repo)))).ThrowsNothing();

    /// <summary>Verifies a tunnel log line only ever yields an absolute HTTPS address with a dotted host, and never throws.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryExtractHttpsUri_AnyLine_YieldsOnlyHttps() =>
        await Assert.That(static () => FuzzInputs.Text.Sample(static line =>
            CliProcessHelpers.TryExtractHttpsUri(line) is not { } uri
            || (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Contains('.', StringComparison.Ordinal)))).ThrowsNothing();

    /// <summary>Verifies the address a tunnel prints is found wherever it sits in a line.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryExtractHttpsUri_AnnouncedAddress_IsFound() =>
        await Assert.That(static () => Gen.Select(Gen.String.AlphaNumeric, FuzzInputs.GitHubName, Gen.String.AlphaNumeric).Sample(static (before, host, after) =>
            CliProcessHelpers.TryExtractHttpsUri($"{before} https://{host}.trycloudflare.com {after}")?.Host
                == $"{host}.trycloudflare.com".ToLowerInvariant())).ThrowsNothing();

    /// <summary>Verifies a configured public address is either refused or read as an HTTP or HTTPS address.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryParseConfiguredUri_AnyText_IsHttpOrRefused() =>
        await Assert.That(static () => FuzzInputs.Text.Sample(static text =>
            TunnelSessionHelpers.TryParseConfiguredUri(text) is not { } uri
            || uri.Scheme == Uri.UriSchemeHttps
            || uri.Scheme == Uri.UriSchemeHttp)).ThrowsNothing();

    /// <summary>Verifies only the exact loopback names count as the owner's own machine.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IsLoopbackHost_AnyHost_TrueOnlyForLoopbackNames() =>
        await Assert.That(static () => FuzzInputs.Text.Sample(static host =>
            RequestAccessHelpers.IsLoopbackHost(host)
                == (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || host is "127.0.0.1" or "::1" or "[::1]"))).ThrowsNothing();
}
