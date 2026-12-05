// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for <see cref="ReviewBodyGuard"/>.</summary>
[DebuggerDisplay("ReviewBodyGuardTests")]
public sealed class ReviewBodyGuardTests
{
    /// <summary>Requester label used in the tests.</summary>
    private const string Requester = "alice";

    /// <summary>Agent name used in the tests.</summary>
    private const string AgentName = "Codex";

    /// <summary>Length of an over-long review.</summary>
    private const int OverLongReviewChars = 100_000;

    /// <summary>Verifies credential-shaped text blocks posting.</summary>
    /// <param name="leak">Text containing a credential.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("token ghp_abcdefghijklmnopqrstuvwxyz0123456789 here")]
    [Arguments("github_pat_11ABCDEFGHIJKLMNOPQRSTUV_xyz")]
    [Arguments("sk-ant-api03-abcdefghijklmnopqrstuvwxyz")]
    [Arguments("prs_abcdefghijklmnopqrstuvwxyz012345")]
    public async Task BuildPostableBody_CredentialInOutput_Throws(string leak) =>
        await Assert.That(() => ReviewBodyGuard.BuildPostableBody(leak, Requester, AgentName)).Throws<InvalidOperationException>();

    /// <summary>Verifies a private key header blocks posting. The text is assembled at run time so it never sits in source as a key.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_PrivateKeyInOutput_Throws()
    {
        var leak = string.Join(' ', "-----BEGIN", "OPENSSH", "PRIVATE", "KEY-----");

        await Assert.That(() => ReviewBodyGuard.BuildPostableBody(leak, Requester, AgentName)).Throws<InvalidOperationException>();
    }

    /// <summary>Verifies short prefixes in normal prose are not mistaken for credentials.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindSecretMarker_PrefixWithoutTokenBody_ReturnsNull() =>
        await Assert.That(ReviewBodyGuard.FindSecretMarker("The ghp_ prefix marks a GitHub token.")).IsNull();

    /// <summary>Verifies the header names the requester without Markdown that could ping users or add links.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_MarkdownInLabel_IsStripped()
    {
        var body = ReviewBodyGuard.BuildPostableBody("Looks fine.", "@everyone [click](https://evil.example)", AgentName);

        await Assert.That(body).DoesNotContain("@everyone");
        await Assert.That(body).DoesNotContain("](");
        await Assert.That(body).Contains("never approves");
    }

    /// <summary>Verifies an empty answer is not posted.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_EmptyOutput_Throws() =>
        await Assert.That(static () => ReviewBodyGuard.BuildPostableBody("   ", Requester, AgentName)).Throws<InvalidOperationException>();

    /// <summary>Verifies long reviews are cut to fit GitHub's limit.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_LongOutput_IsTruncated()
    {
        var body = ReviewBodyGuard.BuildPostableBody(new('x', OverLongReviewChars), Requester, AgentName);

        await Assert.That(body.Length).IsLessThanOrEqualTo(ReviewBodyGuard.MaxBodyChars);
    }

    /// <summary>Verifies missing output is refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_NullOutput_Throws() =>
        await Assert.That(static () => ReviewBodyGuard.BuildPostableBody(null, Requester, AgentName)).Throws<InvalidOperationException>();

    /// <summary>Verifies a token prefix at the very end of the review, with nothing after it, is not a leak.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindSecretMarker_PrefixAtEnd_ReturnsNull() =>
        await Assert.That(ReviewBodyGuard.FindSecretMarker("Tokens start with ghp_")).IsNull();

    /// <summary>Verifies a label made only of Markdown characters falls back to a neutral name.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_LabelOfOnlySymbols_UsesNeutralName()
    {
        var body = ReviewBodyGuard.BuildPostableBody("Looks fine.", "[]()@!", AgentName);

        await Assert.That(body).Contains("a collaborator");
    }
}
