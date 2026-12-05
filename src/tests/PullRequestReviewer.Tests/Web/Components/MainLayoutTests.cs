// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Components.Layout;

namespace PullRequestReviewer.Tests.Web.Components;

/// <summary>Tests for <see cref="MainLayout"/>.</summary>
[DebuggerDisplay("MainLayoutTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class MainLayoutTests
{
    /// <summary>Verifies the owner sees the Admin link, a collaborator sees their name, and a signed-out page sees neither.</summary>
    /// <param name="who">Who is signed in.</param>
    /// <param name="ownerNav">Whether the owner controls show.</param>
    /// <param name="guestNav">Whether the collaborator name shows.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("owner", true, false)]
    [Arguments("guest", false, true)]
    [Arguments("signed-out", false, false)]
    [Arguments("none", false, false)]
    public async Task Render_ShowsControlsForCaller(string who, bool ownerNav, bool guestNav, CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);

        var cut = harness.Context.Render<MainLayout>(parameters =>
        {
            _ = parameters.Add(static p => p.Body, "<p id=\"body\">Page body</p>");
            if (who != "none")
            {
                _ = parameters.AddCascadingValue(AuthState(who));
            }
        });

        await Assert.That(cut.Find("#body").TextContent).IsEqualTo("Page body");
        await Assert.That(cut.Markup.Contains("href=\"/admin\"", StringComparison.Ordinal)).IsEqualTo(ownerNav);
        await Assert.That(cut.Markup.Contains("Signed in as", StringComparison.Ordinal)).IsEqualTo(guestNav);
    }

    /// <summary>Picks the sign-in state for <paramref name="who"/>.</summary>
    /// <param name="who">Who is signed in.</param>
    /// <returns>Authentication state task.</returns>
    private static Task<AuthenticationState> AuthState(string who) => who switch
    {
        "owner" => ComponentHarness.Owner,
        "guest" => ComponentHarness.Guest,
        _ => ComponentHarness.SignedOut,
    };
}
