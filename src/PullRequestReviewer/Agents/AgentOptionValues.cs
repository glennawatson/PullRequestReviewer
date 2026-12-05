// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Agents;

/// <summary>Turns typed agent settings into the option values each coding CLI expects.</summary>
public static class AgentOptionValues
{
    /// <summary>Local model providers Codex supports with <c>--oss --local-provider</c>.</summary>
    private static readonly string[] LocalModelProviders = ["ollama", "lmstudio"];

    /// <summary>Gets the local model providers Codex supports.</summary>
    public static IReadOnlyList<string> SupportedLocalModelProviders => LocalModelProviders;

    /// <summary>Gets the effort name used by Claude Code's and Antigravity's <c>--effort</c> option.</summary>
    /// <param name="effort">Effort level.</param>
    /// <returns>The effort name, or <see langword="null"/> to leave the agent's default.</returns>
    public static string? EffortName(ReviewEffort effort) => effort switch
    {
        ReviewEffort.Low => "low",
        ReviewEffort.Medium => "medium",
        ReviewEffort.High => "high",
        ReviewEffort.ExtraHigh => "xhigh",
        ReviewEffort.Max => "max",
        _ => null,
    };

    /// <summary>Gets the reasoning effort name Codex reads from <c>model_reasoning_effort</c>. Codex's highest level is <c>xhigh</c>, so Max maps to it.</summary>
    /// <param name="effort">Effort level.</param>
    /// <returns>The effort name, or <see langword="null"/> to leave the agent's default.</returns>
    public static string? CodexEffortName(ReviewEffort effort) =>
        effort == ReviewEffort.Max ? EffortName(ReviewEffort.ExtraHigh) : EffortName(effort);

    /// <summary>Formats a spending limit for Claude Code's <c>--max-budget-usd</c> option.</summary>
    /// <param name="maxBudgetUsd">Limit in US dollars.</param>
    /// <returns>The value, or <see langword="null"/> when no limit is set.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the limit is zero or negative.</exception>
    public static string? FormatBudget(decimal? maxBudgetUsd)
    {
        if (maxBudgetUsd is not { } budget)
        {
            return null;
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget, nameof(maxBudgetUsd));
        return budget.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Checks a Codex local model provider name.</summary>
    /// <param name="provider">Provider name.</param>
    /// <returns>The lower-case provider, or <see langword="null"/> when none is set.</returns>
    /// <exception cref="ArgumentException">Thrown when the provider is not one Codex supports.</exception>
    public static string? RequireLocalModelProvider(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            return null;
        }

        var trimmed = provider.Trim();
        foreach (var supported in LocalModelProviders)
        {
            if (string.Equals(supported, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return supported;
            }
        }

        throw new ArgumentException($"Codex supports the local model providers {string.Join(" and ", LocalModelProviders)}.", nameof(provider));
    }
}
