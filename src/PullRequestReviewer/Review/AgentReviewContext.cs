// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Dependencies;

namespace PullRequestReviewer.Review;

/// <summary>Groups parameters passed to the coding agent for drafting and verifying a pull request review.</summary>
/// <param name="Owner">The allowed repository owner.</param>
/// <param name="Repository">The repository name.</param>
/// <param name="PullNumber">The pull request number.</param>
/// <param name="Workspace">The isolated scratch workspace.</param>
/// <param name="RequireDependencyScratchCheck">Whether downloading and inspecting dependencies in the scratch folder is mandatory.</param>
[DebuggerDisplay("AgentReviewContext: {Owner}/{Repository}#{PullNumber}")]
public sealed record AgentReviewContext(
    string Owner,
    string Repository,
    int PullNumber,
    PreparedScratchWorkspace Workspace,
    bool RequireDependencyScratchCheck);
