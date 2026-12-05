// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace PullRequestReviewer.Dependencies;

/// <summary>Identifies the package or build ecosystem of a detected dependency update.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DependencyEcosystem>))]
public enum DependencyEcosystem
{
    /// <summary>A NuGet package or MSBuild SDK.</summary>
    NuGet = 0,

    /// <summary>An npm registry package.</summary>
    Npm = 1,

    /// <summary>A GitHub Actions workflow reference.</summary>
    GitHubActions = 2,

    /// <summary>A .NET SDK version pinned in <c>global.json</c>.</summary>
    DotNetSdk = 3,
}
