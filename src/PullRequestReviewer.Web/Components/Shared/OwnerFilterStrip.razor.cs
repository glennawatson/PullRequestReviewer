// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view displaying owner filter chips or the initial Admin Mode setup prompt.</summary>
[DebuggerDisplay("OwnerFilterStrip")]
public partial class OwnerFilterStrip : ReactiveComponentBase<ReviewStudioViewModel>
{
    /// <summary>Gets or sets a value indicating whether the caller is the localhost owner.</summary>
    [Parameter]
    public bool IsLocalOwner { get; set; }

    /// <summary>Updates <see cref="ReviewStudioViewModel.SelectedOwner"/>.</summary>
    /// <param name="owner">Selected owner login or <see langword="null"/>.</param>
    protected void SelectOwner(string? owner)
    {
        if (ViewModel is not null)
        {
            ViewModel.SelectedOwner = owner;
        }
    }
}
