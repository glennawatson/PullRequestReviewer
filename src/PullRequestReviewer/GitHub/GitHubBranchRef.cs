// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a head or base branch reference on a GitHub pull request.</summary>
[DebuggerDisplay("GitHubBranchRef: {Ref} ({Sha})")]
public sealed record GitHubBranchRef
{
    /// <summary>Gets the branch ref name.</summary>
    [JsonPropertyName("ref")]
    public string Ref { get; init; } = string.Empty;

    /// <summary>Gets the commit SHA at the tip of the branch.</summary>
    [JsonPropertyName("sha")]
    public string Sha { get; init; } = string.Empty;
}
