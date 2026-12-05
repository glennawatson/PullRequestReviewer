// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Agents;

/// <summary>Inputs for one read-only agent review run.</summary>
/// <param name="WorkingDirectory">Checked-out pull request folder the agent may read.</param>
/// <param name="Prompt">Review instructions.</param>
/// <param name="ReviewOutputPath">File an agent that cannot print only its final answer writes the review to.</param>
/// <param name="Settings">Active agent settings.</param>
/// <param name="Environment">Allowlisted environment; it never holds a GitHub token.</param>
[DebuggerDisplay("AgentReviewRequest: {WorkingDirectory}")]
public sealed record AgentReviewRequest(
    string WorkingDirectory,
    string Prompt,
    string ReviewOutputPath,
    AgentSettings Settings,
    IReadOnlyDictionary<string, string?> Environment);
