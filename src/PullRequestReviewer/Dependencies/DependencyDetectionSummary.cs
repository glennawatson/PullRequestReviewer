// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Dependencies;

/// <summary>Summarizes dependency detection across a pull request's metadata and changed files.</summary>
/// <param name="IsDependencyUpdate">Whether the pull request updates dependencies by diff or automation metadata.</param>
/// <param name="DetectionReason">Human-readable explanation of why the pull request matched.</param>
/// <param name="Changes">The individual version updates extracted from patches.</param>
[DebuggerDisplay("DependencyDetectionSummary: IsUpdate={IsDependencyUpdate}, Count={Changes.Count}")]
public sealed record DependencyDetectionSummary(
    bool IsDependencyUpdate,
    string DetectionReason,
    IReadOnlyList<DependencyChange> Changes);
