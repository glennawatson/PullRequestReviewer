// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Client.Models;

/// <summary>Identifies the active configuration panel within Owner Admin Mode.</summary>
public enum AdminSectionTab
{
    /// <summary>Dual-port status, tunnel providers, one-click sharing and active invitations.</summary>
    SharingAndTunnels = 0,

    /// <summary>Allowed GitHub organisations, personal accounts and local disk checkout mappings.</summary>
    RepositoriesAndPaths = 1,

    /// <summary>Tunnel tokens, GitHub OAuth settings and AI CLI agent sandbox rules.</summary>
    TokensOAuthAndAgent = 2,

    /// <summary>Chronological security and administrative audit entries.</summary>
    AuditLog = 3,
}
