// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a pull request branch reference.</summary>
[DebuggerDisplay("GitHubBranch: {Ref}")]
public sealed record GitHubBranch
{
    /// <summary>Gets the branch name.</summary>
    [JsonPropertyName("ref")]
    public string Ref { get; init; } = string.Empty;

    /// <summary>Gets the commit SHA.</summary>
    [JsonPropertyName("sha")]
    public string Sha { get; init; } = string.Empty;
}
