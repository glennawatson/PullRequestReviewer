// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Web.Components.Shared;

/// <summary>Interactive list row representing a single indexed <see cref="GitHubRepository"/>.</summary>
[DebuggerDisplay("RepositoryRow: {Repository.FullName}")]
public partial class RepositoryRow : ComponentBase
{
    /// <summary>Gets or sets the repository represented by this row.</summary>
    [Parameter]
    public required GitHubRepository Repository { get; set; }

    /// <summary>Gets or sets a value indicating whether this repository is selected.</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>Gets or sets the selection callback.</summary>
    [Parameter]
    public EventCallback<GitHubRepository> OnSelect { get; set; }

    /// <summary>Invokes <see cref="OnSelect"/> with <see cref="Repository"/>.</summary>
    /// <returns>A task representing the event dispatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task HandleClickAsync() => OnSelect.InvokeAsync(Repository);
}
