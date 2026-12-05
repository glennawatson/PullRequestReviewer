// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Dependencies;

/// <summary>Represents the isolated scratch workspace prepared on the local PC for an agent review job.</summary>
/// <param name="WorkspacePath">The root directory created for the review job.</param>
/// <param name="DependenciesScratchPath">The dedicated subdirectory where the coding agent must download and inspect changed dependencies.</param>
/// <param name="BriefPath">The Markdown file written into the workspace listing the pull request context and detected dependency updates.</param>
/// <param name="Detection">The dependency detection summary for the pull request.</param>
[DebuggerDisplay("PreparedScratchWorkspace: {WorkspacePath}")]
public sealed record PreparedScratchWorkspace(
    string WorkspacePath,
    string DependenciesScratchPath,
    string BriefPath,
    DependencyDetectionSummary Detection);
