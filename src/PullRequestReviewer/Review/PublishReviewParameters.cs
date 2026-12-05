// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Review;

/// <summary>Groups parameters required to publish and confirm a verified review via <c>gh pr review</c>.</summary>
/// <param name="Owner">The allowed repository owner.</param>
/// <param name="Repository">The repository name.</param>
/// <param name="PullNumber">The pull request number.</param>
/// <param name="WorkspacePath">The isolated workspace where the review body file is staged.</param>
/// <param name="VerifiedMarkdown">The verified Markdown review text.</param>
/// <param name="Verdict">The verified review verdict.</param>
[DebuggerDisplay("PublishReviewParameters: {Owner}/{Repository}#{PullNumber} ({Verdict})")]
public sealed record PublishReviewParameters(
    string Owner,
    string Repository,
    int PullNumber,
    string WorkspacePath,
    string VerifiedMarkdown,
    ReviewVerdict Verdict);
