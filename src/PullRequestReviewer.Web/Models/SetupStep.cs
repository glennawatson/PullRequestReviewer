// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Web.Models;

/// <summary>One step in the Admin setup guide.</summary>
/// <param name="Title">Short name of the step.</param>
/// <param name="Hint">What to do next, or what is already done.</param>
/// <param name="Anchor">Element ID of the Admin section for this step.</param>
/// <param name="IsDone">Whether the step is complete.</param>
/// <param name="IsOptional">Whether the step is only needed for sharing with collaborators.</param>
[DebuggerDisplay("SetupStep: {Title} (Done={IsDone})")]
public sealed record SetupStep(string Title, string Hint, string Anchor, bool IsDone, bool IsOptional);
