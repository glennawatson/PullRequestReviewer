// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Dependencies;

/// <summary>Describes a single dependency version change parsed from a pull request diff.</summary>
/// <param name="Ecosystem">The dependency ecosystem.</param>
/// <param name="Name">The package, SDK or action identifier.</param>
/// <param name="PreviousVersion">The removed version string when present in the diff.</param>
/// <param name="NewVersion">The added version string.</param>
/// <param name="SourceFile">The repository-relative file where the change occurred.</param>
[DebuggerDisplay("DependencyChange: {Name} {PreviousVersion} -> {NewVersion}")]
public sealed record DependencyChange(
    DependencyEcosystem Ecosystem,
    string Name,
    string? PreviousVersion,
    string NewVersion,
    string SourceFile);
