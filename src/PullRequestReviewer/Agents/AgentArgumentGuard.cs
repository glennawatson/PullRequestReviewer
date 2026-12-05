// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Agents;

/// <summary>Checks that extra agent arguments from Admin Mode cannot switch off the read-only lockdown.</summary>
public static class AgentArgumentGuard
{
    /// <summary>Validates <paramref name="extraArguments"/> and returns the trimmed, non-empty values.</summary>
    /// <param name="extraArguments">Arguments configured in Admin Mode.</param>
    /// <param name="lockedOptions">Options the agent sets itself to keep the review read-only.</param>
    /// <returns>Arguments that are safe to append.</returns>
    /// <exception cref="ArgumentException">Thrown when an argument bypasses permissions or overrides a locked option.</exception>
    public static List<string> RequireSafe(IReadOnlyList<string> extraArguments, IReadOnlyList<string> lockedOptions)
    {
        ArgumentNullException.ThrowIfNull(extraArguments);
        ArgumentNullException.ThrowIfNull(lockedOptions);

        var safe = new List<string>(extraArguments.Count);
        foreach (var raw in extraArguments)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var value = raw.Trim();
            if (value.StartsWith("--dangerously", StringComparison.OrdinalIgnoreCase) || IsLockedOption(value, lockedOptions))
            {
                throw new ArgumentException($"Extra agent argument '{value}' would loosen the read-only review lockdown and is not allowed.", nameof(extraArguments));
            }

            safe.Add(value);
        }

        return safe;
    }

    /// <summary>Checks whether <paramref name="value"/> is, or assigns, one of <paramref name="lockedOptions"/>.</summary>
    /// <param name="value">Argument text.</param>
    /// <param name="lockedOptions">Locked option names.</param>
    /// <returns><see langword="true"/> when the argument targets a locked option.</returns>
    private static bool IsLockedOption(string value, IReadOnlyList<string> lockedOptions)
    {
        foreach (var option in lockedOptions)
        {
            if (string.Equals(value, option, StringComparison.OrdinalIgnoreCase)
                || value.StartsWith($"{option}=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
