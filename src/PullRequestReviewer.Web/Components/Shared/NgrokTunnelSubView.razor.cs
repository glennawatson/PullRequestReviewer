// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view configuring Ngrok persistent domain, authtoken, and edge OAuth options.</summary>
[DebuggerDisplay("NgrokTunnelSubView")]
public partial class NgrokTunnelSubView : ReactiveComponentBase<AdminViewModel>;
