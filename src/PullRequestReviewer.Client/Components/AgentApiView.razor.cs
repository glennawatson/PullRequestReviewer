// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Client.ViewModels;
using ReactiveUI.Blazor;

namespace PullRequestReviewer.Client.Components;

/// <summary>Displays the self-describing <c>/api/agent/manifest</c> contract alongside C# Refit and curl examples.</summary>
[DebuggerDisplay("AgentApiView")]
public partial class AgentApiView : ReactiveComponentBase<StudioViewModel>
{
    /// <summary>Formats a copy-ready C# Refit example targeting <paramref name="baseUrl"/>.</summary>
    /// <param name="baseUrl">Resolved host base URL.</param>
    /// <returns>C# code snippet.</returns>
    private static string BuildCSharpSnippet(string baseUrl) =>
        $$"""
        using PullRequestReviewer.Http;
        using PullRequestReviewer.Review;

        using var http = new HttpClient { BaseAddress = new Uri("{{baseUrl}}") };
        var client = ReviewerRefitFactory.CreateReviewerApi(http, bearerToken: "prr_...");

        var manifest = await client.GetAgentManifestAsync(cancellationToken);
        var result = await client.RunReviewToCompletionAsync(
            new TriggerReviewRequest("glennawatson", "HyperPDFLibrary", PullNumber: 42),
            cancellationToken);
        """;

    /// <summary>Formats a copy-ready synchronous curl example targeting <paramref name="baseUrl"/>.</summary>
    /// <param name="baseUrl">Resolved host base URL.</param>
    /// <returns>Shell curl snippet.</returns>
    private static string BuildCurlSnippet(string baseUrl) =>
        $$"""
        curl -sS -X POST "{{baseUrl}}/api/agent/reviews/run" \
          -H "Authorization: Bearer prr_..." \
          -H "Content-Type: application/json" \
          -d '{"owner":"glennawatson","repository":"HyperPDFLibrary","pullNumber":42}'
        """;
}
