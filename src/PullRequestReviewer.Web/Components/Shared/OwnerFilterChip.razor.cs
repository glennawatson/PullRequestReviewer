// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Filter chip button selecting a single GitHub owner or all owners.</summary>
[DebuggerDisplay("OwnerFilterChip: {Owner}")]
public partial class OwnerFilterChip : ComponentBase
{
    /// <summary>Gets or sets the owner login, or <see langword="null"/> for all owners.</summary>
    [Parameter]
    public string? Owner { get; set; }

    /// <summary>Gets or sets a value indicating whether this chip is active.</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>Gets or sets the callback invoked when clicked.</summary>
    [Parameter]
    public EventCallback<string?> OnSelected { get; set; }

    /// <summary>Invokes <see cref="OnSelected"/> with <see cref="Owner"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleClickAsync() => OnSelected.InvokeAsync(Owner);
}
