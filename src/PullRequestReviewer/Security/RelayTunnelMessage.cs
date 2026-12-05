// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Security;

/// <summary>Wire envelope exchanged over a managed outbound WebSocket relay connection.</summary>
[DebuggerDisplay("RelayTunnelMessage: {Kind} {RequestId}")]
public sealed record RelayTunnelMessage
{
    /// <summary>Gets the frame kind (<c>welcome</c>, <c>request</c> or <c>response</c>).</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>Gets the correlation identifier for proxied HTTP calls.</summary>
    public string? RequestId { get; init; }

    /// <summary>Gets the public HTTPS URL assigned by the relay on <c>welcome</c>.</summary>
    public string? PublicUrl { get; init; }

    /// <summary>Gets the HTTP method on <c>request</c> frames.</summary>
    public string? Method { get; init; }

    /// <summary>Gets the relative path and query on <c>request</c> frames.</summary>
    public string? PathAndQuery { get; init; }

    /// <summary>Gets the HTTP status code on <c>response</c> frames.</summary>
    public int StatusCode { get; init; }

    /// <summary>Gets the single-valued headers dictionary.</summary>
    public Dictionary<string, string>? Headers { get; init; }

    /// <summary>Gets the base64-encoded request or response body.</summary>
    public string? BodyBase64 { get; init; }
}
