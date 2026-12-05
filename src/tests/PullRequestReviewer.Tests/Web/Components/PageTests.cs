// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Bunit;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Components.Pages;

namespace PullRequestReviewer.Tests.Web.Components;

/// <summary>Tests for the <see cref="Home"/> and <see cref="Admin"/> pages.</summary>
[DebuggerDisplay("PageTests")]
[NotInParallel(nameof(WebAppHarness))]
public sealed class PageTests
{
    /// <summary>Text shown when a page has no signed-in user.</summary>
    private const string SessionEnded = "Your session has ended";

    /// <summary>Text shown to anyone but the owner on the Admin page.</summary>
    private const string OwnerOnly = "Admin is only available on this machine";

    /// <summary>Verifies the studio shows "Owner" or "Collaborator" for a signed-in user, and a session-ended note otherwise.</summary>
    /// <param name="who">Who is signed in.</param>
    /// <param name="expected">Text the page shows.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("owner", "Owner")]
    [Arguments("guest", "Collaborator")]
    [Arguments("signed-out", SessionEnded)]
    [Arguments("none", SessionEnded)]
    public async Task Home_ShowsStudioForSignedInUser(string who, string expected, CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);

        var cut = harness.Context.Render<Home>(parameters => AddAuth(parameters, who));

        await Assert.That(cut.Markup).Contains(expected);
    }

    /// <summary>Verifies only the owner sees the Admin panel.</summary>
    /// <param name="who">Who is signed in.</param>
    /// <param name="expected">Text the page shows.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("owner", "Every change is written to the audit log")]
    [Arguments("guest", OwnerOnly)]
    [Arguments("signed-out", OwnerOnly)]
    [Arguments("none", OwnerOnly)]
    public async Task Admin_ShowsPanelOnlyToOwner(string who, string expected, CancellationToken cancellationToken)
    {
        await using var harness = await ComponentHarness.StartAsync(cancellationToken);

        var cut = harness.Context.Render<Admin>(parameters => AddAuth(parameters, who));

        await Assert.That(cut.Markup).Contains(expected);
    }

    /// <summary>Adds the sign-in state for <paramref name="who"/>, or none at all.</summary>
    /// <typeparam name="TComponent">Component type.</typeparam>
    /// <param name="parameters">Parameter builder.</param>
    /// <param name="who">Who is signed in.</param>
    private static void AddAuth<TComponent>(ComponentParameterCollectionBuilder<TComponent> parameters, string who)
        where TComponent : Microsoft.AspNetCore.Components.IComponent
    {
        var state = who switch
        {
            "owner" => ComponentHarness.Owner,
            "guest" => ComponentHarness.Guest,
            "signed-out" => ComponentHarness.SignedOut,
            _ => null,
        };
        if (state is not null)
        {
            _ = parameters.AddCascadingValue(state);
        }
    }
}
