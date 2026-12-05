// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Web.Models;

/// <summary>Short display names for coding agents shown in badges and run lists.</summary>
public static class AgentLabels
{
    /// <summary>Gets the display name for <paramref name="kind"/>.</summary>
    /// <param name="kind">Agent family.</param>
    /// <returns>Name such as "Claude Code".</returns>
    public static string For(AgentKind kind) => kind switch
    {
        AgentKind.ClaudeCode => "Claude Code",
        AgentKind.Codex => "Codex",
        AgentKind.Antigravity => "Antigravity",
        _ => kind.ToString(),
    };
}
