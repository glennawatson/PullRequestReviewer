// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.GitHub;

/// <summary>Represents a GitHub user or organisation owner.</summary>
/// <param name="Login">GitHub account login.</param>
[DebuggerDisplay("GitHubUser: {Login}")]
public sealed record GitHubUser([property: JsonPropertyName("login")] string Login);
