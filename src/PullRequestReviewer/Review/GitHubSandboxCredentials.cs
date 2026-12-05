// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Review;

/// <summary>Holds the host user's GitHub credentials, CLI configuration folder and Git author identity passed into agent sandboxes.</summary>
/// <param name="GitHubToken">The resolved <c>GH_TOKEN</c> secret, or empty when unauthenticated.</param>
/// <param name="GitHubConfigDirectory">The resolved <c>gh</c> configuration folder path when present on disk.</param>
/// <param name="GitHubLogin">The authenticated GitHub user login.</param>
/// <param name="AuthorName">The Git author display name.</param>
/// <param name="AuthorEmail">The Git author email address.</param>
[DebuggerDisplay("GitHubSandboxCredentials: Login={GitHubLogin}, HasConfig={GitHubConfigDirectory != null}")]
public sealed record GitHubSandboxCredentials(
    string GitHubToken,
    string? GitHubConfigDirectory,
    string? GitHubLogin,
    string? AuthorName,
    string? AuthorEmail);
