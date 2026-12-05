// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Agents;

/// <summary>A pull request checked out for review.</summary>
/// <param name="RootDirectory">Private run folder that is deleted after the run.</param>
/// <param name="RepositoryDirectory">Checkout folder the agent reads.</param>
/// <param name="HeadSha">Commit the agent reviews; the posted review is pinned to it.</param>
[DebuggerDisplay("PullRequestCheckout: {HeadSha}")]
public sealed record PullRequestCheckout(string RootDirectory, string RepositoryDirectory, string HeadSha);
