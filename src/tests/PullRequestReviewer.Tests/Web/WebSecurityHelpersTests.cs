// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Security;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Web;

/// <summary>Tests for <see cref="GuestCircuitLimiter"/>, <see cref="AuditLogForwarder"/>, <see cref="SignInPage"/> and <see cref="AgentLabels"/>.</summary>
[DebuggerDisplay("WebSecurityHelpersTests")]
public sealed class WebSecurityHelpersTests
{
    /// <summary>First invite ID.</summary>
    private const string FirstInvite = "inv-1";

    /// <summary>Second invite ID.</summary>
    private const string SecondInvite = "inv-2";

    /// <summary>Verifies each invite gets a fixed number of open connections, leaving frees a slot, and unknown invites are ignored.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GuestCircuitLimiter_CapsConnectionsPerInvite()
    {
        var limiter = new GuestCircuitLimiter();
        for (var i = 0; i < GuestCircuitLimiter.Limit; i++)
        {
            await Assert.That(limiter.TryEnter(FirstInvite)).IsTrue();
        }

        await Assert.That(limiter.TryEnter(FirstInvite)).IsFalse();
        await Assert.That(limiter.TryEnter(SecondInvite)).IsTrue();

        limiter.Exit(FirstInvite);
        limiter.Exit("unknown");
        limiter.Exit(SecondInvite);

        await Assert.That(limiter.TryEnter(FirstInvite)).IsTrue();
        await Assert.That(limiter.TryEnter(SecondInvite)).IsTrue();
    }

    /// <summary>Verifies denied events are logged as warnings and others as information.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AuditLogForwarder_WritesByOutcome()
    {
        using var auditLog = new SecurityAuditLog(TimeProvider.System);
        var factory = new CapturingLoggerFactory();
        using (AuditLogForwarder.Attach(auditLog, factory))
        {
            _ = auditLog.Record("auth", "sign_in", AuditOutcomes.Denied, "anonymous", "guest-port", null, "bad invite");
            _ = auditLog.Record("review", "review.request", AuditOutcomes.Success, "owner", null, "pr", null);
        }

        await Assert.That(factory.Category).IsEqualTo(AuditLogForwarder.CategoryName);
        await Assert.That(factory.Entries[0].Level).IsEqualTo(LogLevel.Warning);
        await Assert.That(factory.Entries[0].Message).Contains("auth.sign_in denied");
        await Assert.That(factory.Entries[1].Level).IsEqualTo(LogLevel.Information);
    }

    /// <summary>Verifies the sign-in page shows the error banner only when asked.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SignInPage_ShowsErrorOnlyWhenAsked()
    {
        await Assert.That(SignInPage.Render(showError: true)).Contains("banner-error");
        await Assert.That(SignInPage.Render(showError: false)).DoesNotContain("banner-error");
    }

    /// <summary>Verifies each agent has a friendly name, and an unknown value falls back to its number.</summary>
    /// <param name="kind">Agent kind.</param>
    /// <param name="expected">Expected name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AgentKind.ClaudeCode, "Claude Code")]
    [Arguments(AgentKind.Codex, "Codex")]
    [Arguments(AgentKind.Antigravity, "Antigravity")]
    [Arguments((AgentKind)99, "99")]
    public async Task AgentLabels_ForEachKind(AgentKind kind, string expected) =>
        await Assert.That(AgentLabels.For(kind)).IsEqualTo(expected);

    /// <summary>Logger factory that records what is written.</summary>
    [DebuggerDisplay("CapturingLoggerFactory")]
    private sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
    {
        /// <summary>Gets the category of the last logger created.</summary>
        public string? Category { get; private set; }

        /// <summary>Gets the written entries.</summary>
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        /// <inheritdoc />
        public void AddProvider(ILoggerProvider provider)
        {
        }

        /// <inheritdoc />
        public ILogger CreateLogger(string categoryName)
        {
            Category = categoryName;
            return this;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));

        /// <inheritdoc />
        public void Dispose()
        {
        }
    }
}
