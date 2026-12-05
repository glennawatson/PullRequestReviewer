// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Web.Components.Layout;

/// <summary>Main shell layout displaying brand chrome, tunnel status, and caller navigation controls.</summary>
[DebuggerDisplay("MainLayout: {_requester}")]
public partial class MainLayout : LayoutComponentBase
{
    /// <summary>Signed-in user, or <see langword="null"/> when signed out.</summary>
    private ReviewRequester? _requester;

    /// <summary>Gets or sets the injected tunnel host.</summary>
    [Inject]
    public TunnelHost TunnelHost { get; set; } = null!;

    /// <summary>Gets or sets the cascading authentication state.</summary>
    [CascadingParameter]
    public Task<AuthenticationState>? AuthStateTask { get; set; }

    /// <summary>Gets the current tunnel status snapshot.</summary>
    protected TunnelStatus CurrentTunnelStatus => TunnelHost.Current;

    /// <summary>Gets a value indicating whether the owner is signed in.</summary>
    protected bool IsOwner => _requester is { IsOwner: true };

    /// <summary>Gets a value indicating whether a collaborator is signed in.</summary>
    protected bool IsGuest => _requester is { IsOwner: false };

    /// <summary>Gets the signed-in user's display name.</summary>
    protected string CallerLabel => _requester?.Label ?? string.Empty;

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        if (AuthStateTask is null)
        {
            _requester = null;
            return;
        }

        var state = await AuthStateTask.ConfigureAwait(true);
        _requester = RequestAccessHelpers.ToRequester(state.User);
    }
}
