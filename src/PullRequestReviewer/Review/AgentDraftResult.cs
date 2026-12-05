// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Review;

/// <summary>Captures the drafted review output produced by the primary coding agent invocation.</summary>
/// <param name="DraftMarkdown">The drafted review body.</param>
/// <param name="ProposedVerdict">The verdict proposed by the agent.</param>
[DebuggerDisplay("AgentDraftResult: {ProposedVerdict} (Length={DraftMarkdown.Length})")]
public sealed record AgentDraftResult(string DraftMarkdown, ReviewVerdict ProposedVerdict);
