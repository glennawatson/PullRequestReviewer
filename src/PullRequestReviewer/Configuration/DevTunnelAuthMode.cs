// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Controls how Microsoft Dev Tunnels authenticates incoming connections before forwarding to localhost.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DevTunnelAuthMode>))]
public enum DevTunnelAuthMode
{
    /// <summary>Allows anonymous tunnel connections while the web app enforces its own invite session cookie.</summary>
    AnonymousWithAppInvite = 0,

    /// <summary>Requires Microsoft Entra organisation OAuth login (<c>--org</c>) at the tunnel edge.</summary>
    OrganizationOAuth = 1,

    /// <summary>Restricts tunnel connections to the signed-in GitHub or Microsoft tunnel owner account.</summary>
    OwnerOAuthOnly = 2,
}
