// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Row displaying an allowed GitHub organisation or personal username in Admin Mode.</summary>
[DebuggerDisplay("AllowedOwnerRow: {Owner}")]
public partial class AllowedOwnerRow : ComponentBase
{
    /// <summary>Gets or sets the GitHub owner login.</summary>
    [Parameter]
    public required string Owner { get; set; }

    /// <summary>Gets or sets the callback invoked when removed.</summary>
    [Parameter]
    public EventCallback<string> OnRemove { get; set; }

    /// <summary>Invokes <see cref="OnRemove"/> for <see cref="Owner"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleRemoveAsync() => OnRemove.InvokeAsync(Owner);
}
