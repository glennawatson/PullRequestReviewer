// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Controls sandbox boundaries and credential passthrough for local CLI coding agents.</summary>
[DebuggerDisplay("AgentSandboxOptions: Enabled={EnableWorkspaceSandbox}, PassGhCredentials={PassthroughGitHubCredentials}")]
public sealed record AgentSandboxOptions
{
    /// <summary>Gets a value indicating whether workspace-scoped sandbox flags and settings are applied to the CLI agent.</summary>
    public bool EnableWorkspaceSandbox { get; init; } = true;

    /// <summary>Gets a value indicating whether host <c>gh</c> credentials and config folder are passed into the agent sandbox.</summary>
    public bool PassthroughGitHubCredentials { get; init; } = true;

    /// <summary>Gets a value indicating whether the host's GitHub login, name and email are passed into the agent environment.</summary>
    public bool PassthroughGitUserIdentity { get; init; } = true;

    /// <summary>Gets an optional override path to the user's <c>gh</c> CLI configuration folder.</summary>
    public string? GitHubConfigDirectory { get; init; }

    /// <summary>Gets additional read-only directories explicitly exposed to the agent sandbox.</summary>
    public IReadOnlyList<string> AdditionalAllowedDirectories { get; init; } = [];
}
