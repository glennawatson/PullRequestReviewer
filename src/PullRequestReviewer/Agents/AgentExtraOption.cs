// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace PullRequestReviewer.Agents;

/// <summary>An optional command-line option Admin offers as a choice for one coding agent.</summary>
/// <param name="Argument">The argument added to the agent's command, for example <c>--verbose</c> or <c>--print-timeout=20m</c>.</param>
/// <param name="Description">What the option does, in plain words.</param>
[DebuggerDisplay("AgentExtraOption: {Argument}")]
public sealed record AgentExtraOption(string Argument, string Description)
{
    /// <summary>Gets the option name, without any <c>=value</c> part.</summary>
    public string Name => Argument.IndexOf('=', StringComparison.Ordinal) is var equals and >= 0 ? Argument[..equals] : Argument;

    /// <summary>Checks whether <paramref name="argument"/> sets this option, with or without a value.</summary>
    /// <param name="argument">One argument from the extra options.</param>
    /// <returns><see langword="true"/> when the argument is this option.</returns>
    public bool Matches(string argument) =>
        string.Equals(argument, Name, StringComparison.Ordinal) || argument.StartsWith($"{Name}=", StringComparison.Ordinal);
}
