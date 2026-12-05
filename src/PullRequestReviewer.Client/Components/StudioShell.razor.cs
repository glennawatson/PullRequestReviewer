// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Client.Models;
using PullRequestReviewer.Client.ViewModels;
using ReactiveUI.Blazor;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders the top-level studio navigation shell, status banner and active workspace view.</summary>
[DebuggerDisplay("StudioShell: Tab={ViewModel?.ActiveTab}")]
public partial class StudioShell : ReactiveInjectableComponentBase<StudioViewModel>
{
    /// <summary>Gets or sets the Blazor navigation manager used to inspect and scrub URL fragments.</summary>
    [Inject]
    public NavigationManager Navigation { get; set; } = default!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (ViewModel is { } vm)
        {
            await vm.InitializeAsync(
                Navigation.Uri,
                _ => Navigation.NavigateTo("/", forceLoad: false, replace: true),
                CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>Switches to the requested workspace tab.</summary>
    /// <param name="tab">Target tab.</param>
    /// <returns>A task representing the tab switch.</returns>
    private Task SelectTabAsync(StudioTab tab) =>
        ViewModel is { } vm ? vm.SelectTabAsync(tab, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Logs out the current session.</summary>
    /// <returns>A task representing the logout operation.</returns>
    private Task LogoutAsync() =>
        ViewModel is { } vm ? vm.LogoutAsync(CancellationToken.None) : Task.CompletedTask;
}
