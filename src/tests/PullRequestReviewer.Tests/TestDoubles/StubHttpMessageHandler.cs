// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Text;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Deterministic <see cref="HttpMessageHandler"/> serving canned JSON payloads for <c>IGitHubApi</c> tests.</summary>
[DebuggerDisplay("StubHttpMessageHandler")]
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    /// <summary>Responder function mapping a request path to a status code and JSON body.</summary>
    private readonly Func<HttpRequestMessage, (HttpStatusCode Status, string Json)> _responder;

    /// <summary>Initializes a new instance of the <see cref="StubHttpMessageHandler"/> class.</summary>
    /// <param name="responder">Request responder callback.</param>
    public StubHttpMessageHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Json)> responder)
    {
        ArgumentNullException.ThrowIfNull(responder);
        _responder = responder;
    }

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (status, json) = _responder(request);
        var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json"), RequestMessage = request };
        return Task.FromResult(response);
    }
}
