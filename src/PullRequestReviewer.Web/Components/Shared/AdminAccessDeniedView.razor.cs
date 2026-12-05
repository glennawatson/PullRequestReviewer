// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view rendered when a non-owner attempts to render the Admin Mode route.</summary>
[DebuggerDisplay("AdminAccessDeniedView")]
public partial class AdminAccessDeniedView : ComponentBase;
