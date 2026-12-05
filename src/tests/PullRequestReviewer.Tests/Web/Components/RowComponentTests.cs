// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Bunit;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Components.Shared;

namespace PullRequestReviewer.Tests.Web.Components;

/// <summary>Tests for the rows and badges that take plain parameters: <see cref="InviteRow"/>, <see cref="RepositoryRow"/>, <see cref="ReviewRunRow"/>, <see cref="TunnelStatusBadge"/>.</summary>
[DebuggerDisplay("RowComponentTests")]
public sealed class RowComponentTests
{
    /// <summary>Invite ID used by the tests.</summary>
    private const string InviteId = "inv-1";

    /// <summary>Verifies an invite row says whether the invite was used, and its button revokes that invite.</summary>
    /// <param name="used">Whether the invite has been used.</param>
    /// <param name="expected">Text the row shows.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(true, "last sign-in")]
    [Arguments(false, "never used")]
    public async Task InviteRow_ShowsUseAndRevokes(bool used, string expected)
    {
        await using var context = new BunitContext();
        var now = TimeProvider.System.GetUtcNow();
        string? revoked = null;
        var cut = context.Render<InviteRow>(p => p
            .Add(static x => x.Invite, new(InviteId, "bob", now, now.AddDays(1), used ? 1 : 0, used ? now : null))
            .Add(static x => x.OnRevoke, id => revoked = id));

        await cut.Find("button").ClickAsync(new());

        await Assert.That(cut.Markup).Contains(expected);
        await Assert.That(revoked).IsEqualTo(InviteId);
    }

    /// <summary>Verifies a repository row marks repositories that have a local folder.</summary>
    /// <param name="localPath">Local folder, or empty for none.</param>
    /// <param name="hasBadge">Whether the Local badge shows.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("/home/me/src/ReactiveUI", true)]
    [Arguments("", false)]
    public async Task RepositoryRow_MarksLocalFolder(string localPath, bool hasBadge)
    {
        await using var context = new BunitContext();
        var repository = new GitHubRepository("ReactiveUI", "reactiveui/ReactiveUI", new("reactiveui"), Description: null, IsPrivate: false, HtmlUrl: null, PushedAt: null, localPath);

        var cut = context.Render<RepositoryRow>(p => p.Add(static x => x.Repository, repository).Add(static x => x.Selected, true));

        await Assert.That(cut.Markup.Contains(">Local<", StringComparison.Ordinal)).IsEqualTo(hasBadge);
    }

    /// <summary>Verifies a run row colours its status and offers Stop only while the run is queued or running.</summary>
    /// <param name="status">Run status.</param>
    /// <param name="badge">Expected badge class, or empty for none.</param>
    /// <param name="canStop">Whether Stop shows.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(ReviewRunStatus.Queued, "", true)]
    [Arguments(ReviewRunStatus.Running, "badge-warn", true)]
    [Arguments(ReviewRunStatus.Completed, "badge-live", false)]
    [Arguments(ReviewRunStatus.Failed, "badge-error", false)]
    [Arguments(ReviewRunStatus.Canceled, "", false)]
    public async Task ReviewRunRow_ShowsStatus(ReviewRunStatus status, string badge, bool canStop)
    {
        await using var context = new BunitContext();
        using var run = new ReviewRun("run-1", new("reactiveui", "ReactiveUI", 1), AgentKind.ClaudeCode, ReviewRequester.Owner, TimeProvider.System.GetUtcNow());
        if (status != ReviewRunStatus.Queued)
        {
            run.MarkRunning();
        }

        if (status is not (ReviewRunStatus.Queued or ReviewRunStatus.Running))
        {
            run.MarkFinished(status, TimeProvider.System.GetUtcNow());
        }

        var cut = context.Render<ReviewRunRow>(p => p.Add(static x => x.Run, run));

        await Assert.That(cut.Find(".badge").ClassName!.Trim()).IsEqualTo($"badge {badge}".Trim());
        await Assert.That(cut.FindAll(".btn-danger").Count).IsEqualTo(canStop ? 1 : 0);
    }

    /// <summary>Verifies the sharing badge says whether a tunnel is open, with the public host when there is one.</summary>
    /// <param name="open">Whether the tunnel is open.</param>
    /// <param name="address">Public address, or empty for none.</param>
    /// <param name="expected">Text the badge shows.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(true, "https://reviews.example.com", "Sharing · reviews.example.com")]
    [Arguments(true, "", "Sharing")]
    [Arguments(false, "", "Not shared")]
    public async Task TunnelStatusBadge_ShowsOpenTunnel(bool open, string address, string expected)
    {
        await using var context = new BunitContext();
        var status = new TunnelStatus(open, TunnelKind.Manual, address.Length > 0 ? new Uri(address) : null, "status");

        var cut = context.Render<TunnelStatusBadge>(p => p.Add(static x => x.Status, status));

        await Assert.That(cut.Find(".status-pill").TextContent.Trim()).IsEqualTo(expected);
    }
}
