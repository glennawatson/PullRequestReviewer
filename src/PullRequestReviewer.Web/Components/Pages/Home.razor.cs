// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Web.Components.Pages;

/// <summary>Root page hosting the interactive <see cref="Shared.ReviewStudioView"/>.</summary>
[DebuggerDisplay("Home: {Requester}")]
public partial class Home : ComponentBase
{
    /// <summary>Gets or sets the cascading authentication state. It changes when a revoked session is re-checked.</summary>
    [CascadingParameter]
    public Task<AuthenticationState>? AuthStateTask { get; set; }

    /// <summary>Gets the signed-in user, or <see langword="null"/> once the session has ended.</summary>
    protected ReviewRequester? Requester { get; private set; }

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        if (AuthStateTask is null)
        {
            Requester = null;
            return;
        }

        var state = await AuthStateTask.ConfigureAwait(true);
        Requester = RequestAccessHelpers.ToRequester(state.User);
    }
}
