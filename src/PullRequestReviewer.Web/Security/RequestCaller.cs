// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Web.Security;

/// <summary>Describes the caller identity resolved for an incoming HTTP request.</summary>
/// <param name="IsLocalOwner"><see langword="true"/> when connected directly over loopback with no tunnel or proxy headers.</param>
/// <param name="IsAuthenticated"><see langword="true"/> for the local owner or a guest holding a valid session cookie.</param>
/// <param name="Label">Display label (<c>owner</c> or the redeemed invite label).</param>
[DebuggerDisplay("RequestCaller: Label={Label}, Owner={IsLocalOwner}, Auth={IsAuthenticated}")]
public sealed record RequestCaller(bool IsLocalOwner, bool IsAuthenticated, string Label);
