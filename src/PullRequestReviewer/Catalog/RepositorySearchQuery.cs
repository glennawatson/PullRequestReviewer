// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Catalog;

/// <summary>Represents a reactive typeahead query emitted as a user types.</summary>
/// <param name="Text">The user's search text.</param>
/// <param name="OwnerFilter">An optional owner login filter.</param>
/// <param name="Limit">The maximum results requested.</param>
[DebuggerDisplay("RepositorySearchQuery: {Text} (Limit={Limit})")]
public sealed record RepositorySearchQuery(string Text, string? OwnerFilter = null, int Limit = 25);
