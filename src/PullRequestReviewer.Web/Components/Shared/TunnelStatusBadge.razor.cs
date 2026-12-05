// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Displays the current localhost-only or live tunnel sharing badge in the header.</summary>
[DebuggerDisplay("TunnelStatusBadge: Open={Status.IsOpen}")]
public partial class TunnelStatusBadge : ComponentBase
{
    /// <summary>Gets or sets the tunnel status snapshot.</summary>
    [Parameter]
    public required TunnelStatus Status { get; set; }
}
