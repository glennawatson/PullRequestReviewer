// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Identifies whether an allowed GitHub account is an organisation or a personal account.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RepositorySourceKind>))]
public enum RepositorySourceKind
{
    /// <summary>A GitHub organisation.</summary>
    Organisation = 0,

    /// <summary>A personal GitHub user account.</summary>
    Personal = 1,
}
