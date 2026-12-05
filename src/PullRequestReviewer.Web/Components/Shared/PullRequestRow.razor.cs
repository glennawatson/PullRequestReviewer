// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Interactive list row representing an open <see cref="GitHubPullRequest"/>.</summary>
[DebuggerDisplay("PullRequestRow: #{PullRequest.Number}")]
public partial class PullRequestRow : ComponentBase
{
    /// <summary>Gets or sets the pull request represented by this row.</summary>
    [Parameter]
    public required GitHubPullRequest PullRequest { get; set; }

    /// <summary>Gets or sets a value indicating whether this pull request is selected.</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>Gets or sets the selection callback.</summary>
    [Parameter]
    public EventCallback<GitHubPullRequest> OnSelect { get; set; }

    /// <summary>Invokes <see cref="OnSelect"/> with <see cref="PullRequest"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleClickAsync() => OnSelect.InvokeAsync(PullRequest);
}
