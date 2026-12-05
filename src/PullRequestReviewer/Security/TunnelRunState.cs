// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Security;

/// <summary>Represents the current lifecycle state of the opt-in remote tunnel.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TunnelRunState>))]
public enum TunnelRunState
{
    /// <summary>No tunnel is running; the server accepts local loopback connections only.</summary>
    Stopped = 0,

    /// <summary>The tunnel provider is starting and negotiating an external URL.</summary>
    Starting = 1,

    /// <summary>The tunnel is active and accepting valid guest invite tokens.</summary>
    Active = 2,

    /// <summary>The tunnel exited unexpectedly or failed to connect.</summary>
    Faulted = 3,
}
