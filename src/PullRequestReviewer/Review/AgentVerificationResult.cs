// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Review;

/// <summary>Captures the result of the mandatory review verification pass.</summary>
/// <param name="Passed">Whether the review passed verification and is safe to publish.</param>
/// <param name="VerifiedMarkdown">The verified Markdown review body.</param>
/// <param name="FinalVerdict">The verified verdict subject to host approval policy.</param>
/// <param name="ScratchFilesCount">The number of files verified in the dependency scratch directory.</param>
/// <param name="FailureReason">The reason verification failed when <paramref name="Passed"/> is <see langword="false"/>.</param>
[DebuggerDisplay("AgentVerificationResult: Passed={Passed}, Verdict={FinalVerdict}")]
public sealed record AgentVerificationResult(
    bool Passed,
    string VerifiedMarkdown,
    ReviewVerdict FinalVerdict,
    int ScratchFilesCount,
    string? FailureReason);
