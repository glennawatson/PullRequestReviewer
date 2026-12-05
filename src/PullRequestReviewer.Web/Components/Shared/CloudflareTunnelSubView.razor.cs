// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view configuring Cloudflare Quick and Named Tunnel options.</summary>
[DebuggerDisplay("CloudflareTunnelSubView")]
public partial class CloudflareTunnelSubView : ReactiveComponentBase<AdminViewModel>;
