// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Selects the gateway authentication policy enforced by Microsoft Dev Tunnels before traffic reaches the host.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DevTunnelAccessMode>))]
public enum DevTunnelAccessMode
{
    /// <summary>Allows browser reachability at the tunnel edge (<c>--allow-anonymous</c>); the app enforces invite/OAuth security.</summary>
    AnonymousWithAppAuth = 0,

    /// <summary>Requires GitHub or Microsoft OAuth sign-in matching a configured organisation at the Dev Tunnel gateway.</summary>
    OrganisationOAuth = 1,

    /// <summary>Restricts the Dev Tunnel strictly to the authenticated tunnel owner's OAuth identity.</summary>
    PrivateOwnerOAuth = 2,
}
