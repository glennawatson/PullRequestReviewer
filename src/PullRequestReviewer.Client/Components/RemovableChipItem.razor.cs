// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Client.Components;

/// <summary>Renders an editable allow-list chip with a closure-free remove button.</summary>
[DebuggerDisplay("RemovableChipItem: {Text}")]
public partial class RemovableChipItem : ComponentBase
{
    /// <summary>Gets or sets the chip value text.</summary>
    [Parameter]
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the CSS modifier class.</summary>
    [Parameter]
    public string KindClass { get; set; } = string.Empty;

    /// <summary>Gets or sets the callback invoked when removed.</summary>
    [Parameter]
    public EventCallback<string> OnRemove { get; set; }

    /// <summary>Invokes <see cref="OnRemove"/> with <see cref="Text"/>.</summary>
    /// <returns>A task representing the callback.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleRemoveAsync() => OnRemove.InvokeAsync(Text);
}
