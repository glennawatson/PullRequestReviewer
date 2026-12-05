// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.Web.Models;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Numbered checklist at the top of Admin that tells a new owner what to set up next.</summary>
[DebuggerDisplay("SetupGuideView: {Steps.Count} steps")]
public partial class SetupGuideView : ComponentBase
{
    /// <summary>Gets or sets the steps to show.</summary>
    [Parameter]
    public required IReadOnlyList<SetupStep> Steps { get; set; }

    /// <summary>Gets the marker for a step: a tick when done, otherwise its number.</summary>
    /// <param name="step">Step.</param>
    /// <param name="index">Zero-based position.</param>
    /// <returns>Marker text.</returns>
    protected static string StepMark(SetupStep step, int index)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.IsDone ? "✓" : (index + 1).ToString(CultureInfo.InvariantCulture);
    }
}
