// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Reactive Blazor component for owner-only Admin Mode.</summary>
[DebuggerDisplay("AdminPanelView")]
public partial class AdminPanelView : ReactiveInjectableComponentBase<AdminViewModel>
{
    /// <summary>Formats an audit time in the owner's local time.</summary>
    /// <param name="time">Entry time.</param>
    /// <returns>Short local date and time.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static string FormatAuditTime(DateTimeOffset time) =>
        time.ToLocalTime().ToString("d MMM HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Picks the badge style for an audit outcome.</summary>
    /// <param name="outcome">Audit outcome.</param>
    /// <returns>CSS class.</returns>
    protected static string OutcomeClass(string outcome) =>
        outcome switch
        {
            "success" => "badge badge-live",
            "denied" => "badge badge-error",
            "failure" => "badge badge-warn",
            _ => "badge",
        };

    /// <summary>Describes whether the agent, or the container CLI that runs it, is installed.</summary>
    /// <returns>Badge text.</returns>
    protected string InstalledBadgeText()
    {
        // The view model is injected before the first render, so it is never null here or in the handlers below.
        if (!ViewModel!.IsSelectedAgentInstalled)
        {
            return "Not found";
        }

        return ViewModel.Agent.ContainerEnabled ? "Container CLI found" : "Installed";
    }

    /// <summary>Executes <see cref="AdminViewModel.AddOwnerCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnAddOwnerClickedAsync() => _ = await ViewModel!.AddOwnerCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.RemoveOwnerCommand"/>.</summary>
    /// <param name="owner">Owner login to remove.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnRemoveOwnerClickedAsync(string owner) => _ = await ViewModel!.RemoveOwnerCommand.Execute(owner);

    /// <summary>Executes <see cref="AdminViewModel.AddRepositoryCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnAddRepositoryClickedAsync() => _ = await ViewModel!.AddRepositoryCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.RemoveRepositoryCommand"/>.</summary>
    /// <param name="slug">Repository to remove.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnRemoveRepositoryClickedAsync(string slug) => _ = await ViewModel!.RemoveRepositoryCommand.Execute(slug);

    /// <summary>Executes <see cref="AdminViewModel.AddLocationCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnAddLocationClickedAsync() => _ = await ViewModel!.AddLocationCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.RemoveLocationCommand"/>.</summary>
    /// <param name="location">Location mapping to remove.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnRemoveLocationClickedAsync(LocalRepoLocation location) => _ = await ViewModel!.RemoveLocationCommand.Execute(location);

    /// <summary>Executes <see cref="AdminViewModel.SaveSettingsCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnSaveClickedAsync() => _ = await ViewModel!.SaveSettingsCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.AuthorizeProviderCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnAuthorizeProviderClickedAsync() => _ = await ViewModel!.AuthorizeProviderCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.StartSharingCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnStartSharingClickedAsync() => _ = await ViewModel!.StartSharingCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.StopSharingCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnStopSharingClickedAsync() => _ = await ViewModel!.StopSharingCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.MintInviteCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnMintInviteClickedAsync() => _ = await ViewModel!.MintInviteCommand.Execute();

    /// <summary>Executes <see cref="AdminViewModel.RevokeInviteCommand"/>.</summary>
    /// <param name="inviteId">Invite ID to revoke.</param>
    /// <returns>A task representing command execution.</returns>
    private async Task OnRevokeInviteClickedAsync(string inviteId) => _ = await ViewModel!.RevokeInviteCommand.Execute(inviteId);

    /// <summary>Executes <see cref="AdminViewModel.RevokeAllInvitesCommand"/>.</summary>
    /// <returns>A task representing command execution.</returns>
    private async Task OnRevokeAllInvitesClickedAsync() => _ = await ViewModel!.RevokeAllInvitesCommand.Execute();
}
