// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;

namespace PullRequestReviewer.Tests.Agents;

/// <summary>Tests for <see cref="AgentOptionValues"/>.</summary>
[DebuggerDisplay("AgentOptionValuesTests")]
public sealed class AgentOptionValuesTests
{
    /// <summary>Spending limit with a trailing zero.</summary>
    private const decimal BudgetWithTrailingZero = 3.50M;

    /// <summary>A negative spending limit.</summary>
    private const decimal NegativeBudget = -1M;

    /// <summary>Verifies each effort level maps to the name Claude Code and Antigravity use.</summary>
    /// <param name="effort">Effort level.</param>
    /// <param name="expected">Expected name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(ReviewEffort.AgentDefault, null)]
    [Arguments(ReviewEffort.Low, "low")]
    [Arguments(ReviewEffort.Medium, "medium")]
    [Arguments(ReviewEffort.High, "high")]
    [Arguments(ReviewEffort.ExtraHigh, "xhigh")]
    [Arguments(ReviewEffort.Max, "max")]
    public async Task EffortName_EachLevel_MapsToCliName(ReviewEffort effort, string? expected) =>
        await Assert.That(AgentOptionValues.EffortName(effort)).IsEqualTo(expected);

    /// <summary>Verifies Codex's top level is xhigh, so Max maps to it, and other levels keep their names.</summary>
    /// <param name="effort">Effort level.</param>
    /// <param name="expected">Expected name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(ReviewEffort.Max, "xhigh")]
    [Arguments(ReviewEffort.Medium, "medium")]
    [Arguments(ReviewEffort.AgentDefault, null)]
    public async Task CodexEffortName_MapsMaxToExtraHigh(ReviewEffort effort, string? expected) =>
        await Assert.That(AgentOptionValues.CodexEffortName(effort)).IsEqualTo(expected);

    /// <summary>Verifies a spending limit is formatted without trailing zeros, and no limit gives no value.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FormatBudget_FormatsOrSkips()
    {
        await Assert.That(AgentOptionValues.FormatBudget(null)).IsNull();
        await Assert.That(AgentOptionValues.FormatBudget(BudgetWithTrailingZero)).IsEqualTo("3.5");
        await Assert.That(static () => AgentOptionValues.FormatBudget(NegativeBudget)).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Verifies local model providers are matched without case, blank means none, and others are refused.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RequireLocalModelProvider_KnownBlankAndUnknown()
    {
        await Assert.That(AgentOptionValues.SupportedLocalModelProviders).IsEquivalentTo(["ollama", "lmstudio"]);
        await Assert.That(AgentOptionValues.RequireLocalModelProvider("LMStudio")).IsEqualTo("lmstudio");
        await Assert.That(AgentOptionValues.RequireLocalModelProvider("  ")).IsNull();
        await Assert.That(static () => AgentOptionValues.RequireLocalModelProvider("vllm")).Throws<ArgumentException>();
    }
}
