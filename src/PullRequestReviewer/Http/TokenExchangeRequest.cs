// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Http;

/// <summary>Request payload exchanging an owner bootstrap secret or guest invitation token for an HttpOnly session cookie.</summary>
/// <param name="Token">The owner bootstrap token or <c>prr_...</c> guest invitation token.</param>
[DebuggerDisplay("TokenExchangeRequest")]
public sealed record TokenExchangeRequest(string Token);
