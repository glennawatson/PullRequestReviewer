// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Client.ViewModels;
using PullRequestReviewer.Configuration;
using ReactiveUI.Blazor;

namespace PullRequestReviewer.Client.Components;

/// <summary>Displays guest invitation/OAuth sign-in alongside direct local PC owner unlock.</summary>
[DebuggerDisplay("AuthGateView")]
public partial class AuthGateView : ReactiveComponentBase<StudioViewModel>
{
    /// <summary>Formats <paramref name="mode"/> as concise UI text.</summary>
    /// <param name="mode">Configured guest authentication mode.</param>
    /// <returns>Human-readable policy label.</returns>
    private static string FormatGuestPolicy(GuestAuthMode mode) => mode switch
    {
        GuestAuthMode.InviteToken => "Single-use invitation token",
        GuestAuthMode.GitHubOAuth => "Allow-listed GitHub OAuth account",
        GuestAuthMode.InviteOrGitHubOAuth => "Invitation token or GitHub OAuth account",
        GuestAuthMode.InviteAndGitHubOAuth => "Invitation token + GitHub OAuth account",
        _ => mode.ToString(),
    };

    /// <summary>Redeems the entered guest invitation token.</summary>
    /// <returns>A task representing the redemption.</returns>
    private Task RedeemGuestAsync() =>
        ViewModel is { } vm ? vm.RedeemGuestInviteAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Unlocks the local PC owner session.</summary>
    /// <returns>A task representing the sign-in.</returns>
    private Task SignInOwnerAsync() =>
        ViewModel is { } vm ? vm.SignInOwnerAsync(CancellationToken.None) : Task.CompletedTask;
}
