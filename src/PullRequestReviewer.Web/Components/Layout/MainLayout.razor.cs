// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Web.Components.Layout;

/// <summary>Main shell layout displaying brand chrome, tunnel status, and caller navigation controls.</summary>
[DebuggerDisplay("MainLayout: Owner={_isOwner}")]
public partial class MainLayout : LayoutComponentBase
{
    /// <summary>Whether the current circuit belongs to the direct localhost owner.</summary>
    private bool _isOwner = true;

    /// <summary>Authenticated caller label.</summary>
    private string _callerLabel = "owner";

    /// <summary>Gets or sets the injected tunnel host.</summary>
    [Inject]
    public TunnelHost TunnelHost { get; set; } = null!;

    /// <summary>Gets or sets the cascading authentication state.</summary>
    [CascadingParameter]
    public Task<AuthenticationState>? AuthStateTask { get; set; }

    /// <summary>Gets the current tunnel status snapshot.</summary>
    protected TunnelStatus CurrentTunnelStatus => TunnelHost.Current;

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        if (AuthStateTask is null)
        {
            return;
        }

        var state = await AuthStateTask.ConfigureAwait(true);
        var role = state.User.FindFirst(RequestAccessHelpers.RoleClaimType)?.Value;
        _isOwner = string.Equals(role, RequestAccessHelpers.OwnerRoleValue, StringComparison.Ordinal);
        _callerLabel = state.User.Identity?.Name ?? "guest";
    }
}
