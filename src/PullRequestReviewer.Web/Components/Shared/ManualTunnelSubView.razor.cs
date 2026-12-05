// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view configuring the public base URL for a manually operated external tunnel.</summary>
[DebuggerDisplay("ManualTunnelSubView")]
public partial class ManualTunnelSubView : ReactiveComponentBase<AdminViewModel>;
