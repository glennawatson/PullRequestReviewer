// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Http;

/// <summary>Describes a single HTTP endpoint in the agentic API manifest so external AI agents can call the service without a browser.</summary>
/// <param name="Method">The HTTP verb (<c>GET</c>, <c>POST</c>, <c>DELETE</c>).</param>
/// <param name="Path">The route template.</param>
/// <param name="Summary">Concise description of what the endpoint performs.</param>
/// <param name="RequestShape">Optional JSON payload shape description.</param>
/// <param name="ResponseShape">Response type or payload shape description.</param>
[DebuggerDisplay("AgentEndpointDescriptor: {Method} {Path}")]
public sealed record AgentEndpointDescriptor(
    string Method,
    string Path,
    string Summary,
    string? RequestShape,
    string ResponseShape);
