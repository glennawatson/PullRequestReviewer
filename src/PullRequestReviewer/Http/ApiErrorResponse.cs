// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Http;

/// <summary>Standard JSON error payload returned by the Minimal API.</summary>
/// <param name="Error">Concise error message.</param>
[DebuggerDisplay("ApiErrorResponse: {Error}")]
public sealed record ApiErrorResponse(string Error);
