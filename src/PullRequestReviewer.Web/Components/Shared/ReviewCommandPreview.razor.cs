// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Shows the exact command a review runs with the current settings, or the first problem with them.</summary>
[DebuggerDisplay("ReviewCommandPreview")]
public partial class ReviewCommandPreview : ReactiveComponentBase<AgentSetupViewModel>;
