// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Coding agent choices: which agent, model, effort, guidance and the options only that agent offers.</summary>
[DebuggerDisplay("AgentOptionsView")]
public partial class AgentOptionsView : ReactiveComponentBase<AgentSetupViewModel>
{
    /// <summary>Describes how the agent stays read-only and how to sign it in.</summary>
    /// <param name="kind">Agent family.</param>
    /// <returns>One-line hint.</returns>
    protected static string AgentHint(AgentKind kind) => kind switch
    {
        AgentKind.Codex => "Runs in Codex's read-only sandbox. Sign in with a ChatGPT plan or set OPENAI_API_KEY.",
        AgentKind.Antigravity => "Runs in plan mode with Antigravity's sandbox. Sign in with Google or set GEMINI_API_KEY.",
        _ => "Runs in restricted mode with only read, search and list tools. Sign in with a Claude plan or set ANTHROPIC_API_KEY.",
    };
}
