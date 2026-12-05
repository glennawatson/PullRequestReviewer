// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Row displaying a reusable collaborator invitation and its usage/expiry details.</summary>
[DebuggerDisplay("InviteRow: {Invite.Id} ({Invite.Label})")]
public partial class InviteRow : ComponentBase
{
    /// <summary>Gets or sets the invitation record.</summary>
    [Parameter]
    public required InviteRecord Invite { get; set; }

    /// <summary>Gets or sets the revocation callback.</summary>
    [Parameter]
    public EventCallback<string> OnRevoke { get; set; }

    /// <summary>Gets formatted expiry and sign-in usage text.</summary>
    protected string SummaryText
    {
        get
        {
            var expiry = Invite.ExpiresAt is { } exp
                ? string.Create(CultureInfo.InvariantCulture, $"Expires {exp.ToLocalTime():d MMM yyyy, HH:mm}")
                : "No expiry";
            var lastUsed = Invite.LastUsedAt is { } used
                ? string.Create(CultureInfo.InvariantCulture, $"last sign-in {used.ToLocalTime():d MMM, HH:mm}")
                : "never used";
            return string.Create(CultureInfo.InvariantCulture, $"{expiry} · {Invite.AccessCount} sign-ins · {lastUsed}");
        }
    }

    /// <summary>Invokes <see cref="OnRevoke"/> for <see cref="InviteRecord.Id"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleRevokeAsync() => OnRevoke.InvokeAsync(Invite.Id);
}
