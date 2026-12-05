// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Dependencies;

namespace PullRequestReviewer.Review;

/// <summary>Summarizes the current state and verified output of a review job.</summary>
/// <param name="JobId">The unique job identifier.</param>
/// <param name="Owner">The repository owner.</param>
/// <param name="Repository">The repository name.</param>
/// <param name="PullNumber">The pull request number.</param>
/// <param name="PullRequestTitle">The pull request title once fetched.</param>
/// <param name="PullRequestUrl">The GitHub pull request URL.</param>
/// <param name="HeadBranch">The pull request head branch ref.</param>
/// <param name="BaseBranch">The pull request base branch ref.</param>
/// <param name="HeadSha">The pull request head commit SHA.</param>
/// <param name="Stage">The current execution stage.</param>
/// <param name="IsDependencyUpdate">Whether dependency updates were detected or enforced.</param>
/// <param name="DependencyReason">Explanation of why dependency inspection was triggered.</param>
/// <param name="DetectedDependencies">The concrete dependency transitions parsed from diffs.</param>
/// <param name="ScratchFilesCount">The count of files downloaded/inspected in the local dependency scratch folder.</param>
/// <param name="Verdict">The verified GitHub review verdict.</param>
/// <param name="VerificationPassed">Whether the mandatory review check passed.</param>
/// <param name="PublishedReviewUrl">The confirmed GitHub URL after <c>gh pr review</c> succeeded.</param>
/// <param name="VerifiedMarkdown">The verified review Markdown posted to GitHub.</param>
/// <param name="ErrorMessage">The terminal error message when <see cref="Stage"/> is <see cref="ReviewStage.Failed"/>.</param>
/// <param name="CreatedAt">When the job was enqueued.</param>
/// <param name="CompletedAt">When the job finished, failed or cancelled.</param>
/// <param name="TriggeredBy">Describes whether the local owner or an invited guest triggered the job.</param>
[DebuggerDisplay("ReviewJobSummary: {JobId} ({Stage})")]
public sealed record ReviewJobSummary(
    string JobId,
    string Owner,
    string Repository,
    int PullNumber,
    string? PullRequestTitle,
    string? PullRequestUrl,
    string? HeadBranch,
    string? BaseBranch,
    string? HeadSha,
    ReviewStage Stage,
    bool IsDependencyUpdate,
    string? DependencyReason,
    IReadOnlyList<DependencyChange> DetectedDependencies,
    int ScratchFilesCount,
    ReviewVerdict? Verdict,
    bool VerificationPassed,
    string? PublishedReviewUrl,
    string? VerifiedMarkdown,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    string TriggeredBy)
{
    /// <summary>Gets a value indicating whether the job has reached a terminal stage.</summary>
    public bool IsTerminal => Stage is ReviewStage.Completed or ReviewStage.Failed or ReviewStage.Canceled;
}
