// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Http;

/// <summary>Identifies the privilege tier resolved for an incoming HTTP request.</summary>
public enum CallerRoleKind
{
    /// <summary>Unauthenticated visitor.</summary>
    Anonymous = 0,

    /// <summary>Authenticated remote or invited guest restricted to allowed repositories and review actions.</summary>
    Guest = 1,

    /// <summary>Authenticated local PC owner with full administrative and tunnel controls.</summary>
    Owner = 2,
}
