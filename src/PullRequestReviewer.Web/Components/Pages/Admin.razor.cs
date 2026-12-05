// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Web.Components.Pages;

/// <summary>Owner-only Admin Mode page.</summary>
[DebuggerDisplay("Admin: Owner={_isOwner}")]
public partial class Admin : ComponentBase
{
    /// <summary>Whether the caller is verified as the localhost owner.</summary>
    private bool _isOwner;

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
    }
}
