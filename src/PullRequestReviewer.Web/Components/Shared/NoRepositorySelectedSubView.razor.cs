// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Sub-view prompt shown before a repository has been selected.</summary>
[DebuggerDisplay("NoRepositorySelectedSubView")]
public partial class NoRepositorySelectedSubView : ComponentBase;
