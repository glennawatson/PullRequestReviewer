// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Web.ViewModels;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Checkbox that adds one offered option to the agent's extra options, or takes it out.</summary>
[DebuggerDisplay("AgentExtraOptionRow: {Option.Argument}")]
public partial class AgentExtraOptionRow : ComponentBase
{
    /// <summary>Gets or sets the agent settings being edited.</summary>
    [Parameter]
    public required AgentSetupViewModel Setup { get; set; }

    /// <summary>Gets or sets the offered option.</summary>
    [Parameter]
    public required AgentExtraOption Option { get; set; }

    /// <summary>Sets or clears the option to match the checkbox.</summary>
    /// <param name="e">Checkbox change.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void HandleChange(ChangeEventArgs e) => Setup.SetOption(Option, true.Equals(e.Value));
}
