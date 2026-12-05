// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Configuration;

/// <summary>Maps a GitHub owner or <c>owner/repo</c> slug to a local directory on disk to speed up clones.</summary>
/// <param name="Target">GitHub owner login (such as <c>glennawatson</c>) or <c>owner/repo</c> slug.</param>
/// <param name="DirectoryPath">Local folder containing repositories for that owner or that specific checkout.</param>
[DebuggerDisplay("LocalRepoLocation: {Target} -> {DirectoryPath}")]
public sealed record LocalRepoLocation(string Target, string DirectoryPath);
