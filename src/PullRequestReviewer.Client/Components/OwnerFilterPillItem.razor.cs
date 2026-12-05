// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders a single owner filter pill without allocating a per-row loop closure.</summary>
[DebuggerDisplay("OwnerFilterPillItem: {Owner}")]
public partial class OwnerFilterPillItem : ComponentBase
{
    /// <summary>Gets or sets the owner login represented by this pill, or <see langword="null"/> for all sources.</summary>
    [Parameter]
    public string? Owner { get; set; }

    /// <summary>Gets or sets the pill label text.</summary>
    [Parameter]
    public string DisplayText { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional badge text (<c>ORG</c> or <c>USER</c>).</summary>
    [Parameter]
    public string? KindBadge { get; set; }

    /// <summary>Gets or sets the CSS modifier class.</summary>
    [Parameter]
    public string KindClass { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this pill is currently selected.</summary>
    [Parameter]
    public bool IsActive { get; set; }

    /// <summary>Gets or sets the callback invoked when selected.</summary>
    [Parameter]
    public EventCallback<string?> OnSelected { get; set; }

    /// <summary>Invokes <see cref="OnSelected"/> with <see cref="Owner"/>.</summary>
    /// <returns>A task representing the callback.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleClickAsync() => OnSelected.InvokeAsync(Owner);
}
