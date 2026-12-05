// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders an invitation table row with a closure-free revoke button.</summary>
[DebuggerDisplay("InviteRowItem: {Invite?.InviteId}")]
public partial class InviteRowItem : ComponentBase
{
    /// <summary>Gets or sets the invitation descriptor.</summary>
    [Parameter]
    public InviteTokenDescriptor? Invite { get; set; }

    /// <summary>Gets or sets the callback invoked with the invitation identifier when revoked.</summary>
    [Parameter]
    public EventCallback<string> OnRevoke { get; set; }

    /// <summary>Invokes <see cref="OnRevoke"/> for <see cref="Invite"/>.</summary>
    /// <returns>A task representing the callback.</returns>
    private Task HandleRevokeAsync() =>
        Invite is { } inv ? OnRevoke.InvokeAsync(inv.InviteId) : Task.CompletedTask;
}
