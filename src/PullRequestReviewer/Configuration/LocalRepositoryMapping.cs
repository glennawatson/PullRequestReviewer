// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Maps an allowed GitHub owner or <c>owner/repo</c> slug to its local checkout directory on the PC.</summary>
/// <param name="Target">Either an <c>owner</c> login (root folder of checkouts) or an exact <c>owner/repo</c> slug.</param>
/// <param name="LocalPath">The absolute local directory path on the host machine.</param>
[DebuggerDisplay("LocalRepositoryMapping: {Target} -> {LocalPath}")]
public sealed record LocalRepositoryMapping(string Target, string LocalPath);
