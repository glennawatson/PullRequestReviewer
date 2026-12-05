// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a pull request branch reference.</summary>
/// <param name="Ref">Branch name.</param>
/// <param name="Sha">Commit SHA.</param>
[DebuggerDisplay("GitHubBranch: {Ref}")]
public sealed record GitHubBranch(
    [property: JsonPropertyName("ref")] string Ref,
    [property: JsonPropertyName("sha")] string Sha);
