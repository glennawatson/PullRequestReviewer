// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Catalog;

/// <summary>Represents an indexed GitHub repository available for typeahead lookup and review.</summary>
/// <param name="Owner">The owner login.</param>
/// <param name="Name">The repository name.</param>
/// <param name="FullName">The <c>owner/name</c> identifier.</param>
/// <param name="SourceKind">Whether the owner was configured as an organisation or personal account.</param>
/// <param name="Description">The optional short repository description.</param>
/// <param name="DefaultBranch">The default branch name.</param>
/// <param name="IsPrivate">Whether the repository is private.</param>
/// <param name="HtmlUrl">The GitHub browser URL.</param>
/// <param name="PushedAt">The timestamp of the latest push.</param>
/// <param name="LocalCheckoutPath">Optional local folder path on the host PC mapped to this repository.</param>
[DebuggerDisplay("RepositoryEntry: {FullName}")]
public sealed record RepositoryEntry(
    string Owner,
    string Name,
    string FullName,
    RepositorySourceKind SourceKind,
    string? Description,
    string DefaultBranch,
    bool IsPrivate,
    string HtmlUrl,
    DateTimeOffset? PushedAt,
    string? LocalCheckoutPath = null);
