// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Web.Components.Pages;

/// <summary>Root page hosting the interactive <see cref="Shared.ReviewStudioView"/>.</summary>
[DebuggerDisplay("Home: Caller={_callerLabel}")]
public partial class Home : ComponentBase
{
    /// <summary>Whether the current caller is the localhost owner.</summary>
    private bool _isOwner = true;

    /// <summary>Authenticated caller label.</summary>
    private string _callerLabel = "owner";

    /// <summary>Gets or sets the cascading authentication state.</summary>
    [CascadingParameter]
    public Task<AuthenticationState>? AuthStateTask { get; set; }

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
        _callerLabel = state.User.Identity?.Name ?? "owner";
    }
}
