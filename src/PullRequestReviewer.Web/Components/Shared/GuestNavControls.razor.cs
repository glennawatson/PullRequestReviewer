// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Header badge and sign-out button shown to authenticated external collaborators.</summary>
[DebuggerDisplay("GuestNavControls: {CallerLabel}")]
public partial class GuestNavControls : ComponentBase
{
    /// <summary>Gets or sets the authenticated collaborator label.</summary>
    [Parameter]
    public required string CallerLabel { get; set; }
}
