// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Identifies the coding CLI agent dispatched to review pull requests.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentKind>))]
public enum AgentKind
{
    /// <summary>Anthropic Claude Code CLI (<c>claude</c>).</summary>
    ClaudeCode = 0,

    /// <summary>OpenAI Codex CLI (<c>codex</c>).</summary>
    Codex = 1,

    /// <summary>Google Antigravity CLI (<c>agy</c>).</summary>
    Antigravity = 2,
}
