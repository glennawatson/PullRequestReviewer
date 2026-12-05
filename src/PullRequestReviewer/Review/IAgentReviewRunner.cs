// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Review;

/// <summary>Executes the local CLI coding agent to draft and verify a pull request review.</summary>
public interface IAgentReviewRunner
{
    /// <summary>Runs the primary coding agent pass using <c>gh</c> CLI and the prepared scratch workspace.</summary>
    /// <param name="context">The pull request and workspace context.</param>
    /// <param name="onOutputLine">Callback invoked for live agent output lines.</param>
    /// <param name="cancellationToken">Cancels the agent process.</param>
    /// <returns>The drafted review result.</returns>
    Task<AgentDraftResult> DraftReviewAsync(
        AgentReviewContext context,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken);

    /// <summary>Runs the mandatory verification pass auditing the draft review against <c>gh pr diff</c> and scratch artifacts.</summary>
    /// <param name="context">The pull request and workspace context.</param>
    /// <param name="draft">The drafted review to audit.</param>
    /// <param name="onOutputLine">Callback invoked for live verifier output lines.</param>
    /// <param name="cancellationToken">Cancels the verifier process.</param>
    /// <returns>The verified review result.</returns>
    Task<AgentVerificationResult> VerifyReviewAsync(
        AgentReviewContext context,
        AgentDraftResult draft,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken);
}
