// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Agents;

/// <summary>
/// Lists the optional options from each coding CLI's help that are useful for a review, keep the read-only lockdown,
/// and are not already a field of their own in Admin.
/// </summary>
public static class AgentExtraOptionCatalog
{
    /// <summary>Claude Code options.</summary>
    private static readonly AgentExtraOption[] ClaudeCodeOptions =
    [
        new("--verbose", "Show each step the agent takes in the live log."),
        new("--exclude-dynamic-system-prompt-sections", "Leave this machine's details, such as its folders and git status, out of the prompt, so the review only sees the pull request."),
    ];

    /// <summary>Codex options.</summary>
    private static readonly AgentExtraOption[] CodexOptions =
    [
        new("--skip-git-repo-check", "Run even when git does not trust the checkout. This can happen in the sandbox, where the files belong to another user."),
        new("--color=never", "Keep colour codes out of the live log."),
    ];

    /// <summary>Antigravity has no optional options that help a sandboxed review; its useful settings are fields of their own.</summary>
    private static readonly AgentExtraOption[] AntigravityOptions = [];

    /// <summary>Gets the options Admin offers for <paramref name="kind"/>.</summary>
    /// <param name="kind">Coding agent.</param>
    /// <returns>The options, in the order to show them.</returns>
    public static IReadOnlyList<AgentExtraOption> For(AgentKind kind) => kind switch
    {
        AgentKind.Codex => CodexOptions,
        AgentKind.Antigravity => AntigravityOptions,
        _ => ClaudeCodeOptions,
    };
}
