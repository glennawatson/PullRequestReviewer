// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a label attached to a GitHub pull request.</summary>
[DebuggerDisplay("GitHubLabel: {Name}")]
public sealed record GitHubLabel
{
    /// <summary>Gets the label name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;
}
