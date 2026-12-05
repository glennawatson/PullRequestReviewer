// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Represents a parsed pull request or repository reference typed by a user.</summary>
/// <param name="Owner">The repository owner login.</param>
/// <param name="Repository">The repository name.</param>
/// <param name="PullNumber">The optional pull request number when present in the reference.</param>
[DebuggerDisplay("ParsedPullRequestInput: {Owner}/{Repository}#{PullNumber}")]
public sealed record ParsedPullRequestInput(string Owner, string Repository, int? PullNumber);
