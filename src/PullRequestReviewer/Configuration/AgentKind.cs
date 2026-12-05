// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Identifies which local CLI coding agent executes a pull request review.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentKind>))]
public enum AgentKind
{
    /// <summary>Uses the Claude Code CLI (<c>claude -p</c>).</summary>
    ClaudeCode = 0,

    /// <summary>Uses the Codex CLI (<c>codex exec</c>).</summary>
    Codex = 1,

    /// <summary>Uses the Antigravity CLI (<c>agy -p</c>).</summary>
    Antigravity = 2,

    /// <summary>Uses a custom local CLI executable and argument list.</summary>
    Custom = 3,
}
