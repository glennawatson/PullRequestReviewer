// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Security;

/// <summary>Outcome values written to <see cref="AuditEntry.Outcome"/>.</summary>
public static class AuditOutcomes
{
    /// <summary>Gets the outcome for an allowed action that worked.</summary>
    public static string Success => "success";

    /// <summary>Gets the outcome for an action refused by a security check.</summary>
    public static string Denied => "denied";

    /// <summary>Gets the outcome for an allowed action that failed.</summary>
    public static string Failure => "failure";

    /// <summary>Gets the outcome for a notable event that is neither allowed nor refused.</summary>
    public static string Info => "info";
}
