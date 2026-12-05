// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Row displaying tunnel provider installation and capability metadata.</summary>
[DebuggerDisplay("ProviderRow: {Provider.Kind}")]
public partial class ProviderRow : ComponentBase
{
    /// <summary>Gets or sets the provider descriptor.</summary>
    [Parameter]
    public required TunnelProviderInfo Provider { get; set; }
}
