// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Review;

/// <summary>Requests a new verified AI review for a pull request in an allowed repository.</summary>
/// <param name="Owner">The configured GitHub organisation or personal owner.</param>
/// <param name="Repository">The repository name.</param>
/// <param name="PullNumber">The pull request number.</param>
/// <param name="ForceDependencyCheck">When <see langword="true"/>, requires scratch dependency verification even if manifest patches were not auto-detected.</param>
[DebuggerDisplay("TriggerReviewRequest: {Owner}/{Repository}#{PullNumber}")]
public sealed record TriggerReviewRequest(
    string Owner,
    string Repository,
    int PullNumber,
    bool ForceDependencyCheck = false);
