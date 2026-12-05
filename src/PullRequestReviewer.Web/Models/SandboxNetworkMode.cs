// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Web.Models;

/// <summary>Ready-made network choices for the review container.</summary>
public enum SandboxNetworkMode
{
    /// <summary>The engine's default network, with full internet access.</summary>
    FullInternet = 0,

    /// <summary>The internal <c>prr-agents</c> network, which can only reach the allow-list proxy.</summary>
    AllowList = 1,

    /// <summary>No network at all; only works with a local model.</summary>
    None = 2,

    /// <summary>A network and proxy the owner typed in.</summary>
    Custom = 3,
}
