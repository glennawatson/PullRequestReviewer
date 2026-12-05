// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using PullRequestReviewer.Security;

namespace PullRequestReviewer.Web.Security;

/// <summary>Writes security audit entries to the configured <c>Microsoft.Extensions.Logging</c> providers.</summary>
public static partial class AuditLogForwarder
{
    /// <summary>Gets the log category for audit entries, for filtering and routing in logging configuration.</summary>
    public static string CategoryName => "PullRequestReviewer.Audit";

    /// <summary>Subscribes an audit logger to <paramref name="auditLog"/>.</summary>
    /// <param name="auditLog">Security audit log.</param>
    /// <param name="loggerFactory">Logger factory for the configured providers.</param>
    /// <returns>Subscription to dispose at shutdown.</returns>
    public static IDisposable Attach(SecurityAuditLog auditLog, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(auditLog);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        var logger = loggerFactory.CreateLogger(CategoryName);
        return auditLog.Entries.Subscribe(entry => Write(logger, entry));
    }

    /// <summary>Writes one entry; refused actions are warnings so they stand out.</summary>
    /// <param name="logger">Destination logger.</param>
    /// <param name="entry">Audit entry.</param>
    private static void Write(ILogger logger, AuditEntry entry)
    {
        if (string.Equals(entry.Outcome, AuditOutcomes.Denied, StringComparison.Ordinal))
        {
            LogDenied(logger, entry.Category, entry.Action, entry.Actor, entry.Source, entry.Target, entry.Detail);
            return;
        }

        LogEvent(logger, entry.Category, entry.Action, entry.Outcome, entry.Actor, entry.Source, entry.Target, entry.Detail);
    }

    /// <summary>Logs a refused action.</summary>
    /// <param name="logger">Destination logger.</param>
    /// <param name="category">Audit category.</param>
    /// <param name="action">Action.</param>
    /// <param name="actor">Actor.</param>
    /// <param name="source">Source.</param>
    /// <param name="target">Target.</param>
    /// <param name="detail">Detail.</param>
    [LoggerMessage(EventId = 9001, Level = LogLevel.Warning, Message = "AUDIT {Category}.{Action} denied actor={Actor} source={Source} target={Target} detail={Detail}")]
    private static partial void LogDenied(ILogger logger, string category, string action, string actor, string? source, string? target, string? detail);

    /// <summary>Logs any other audited action.</summary>
    /// <param name="logger">Destination logger.</param>
    /// <param name="category">Audit category.</param>
    /// <param name="action">Action.</param>
    /// <param name="outcome">Outcome.</param>
    /// <param name="actor">Actor.</param>
    /// <param name="source">Source.</param>
    /// <param name="target">Target.</param>
    /// <param name="detail">Detail.</param>
    [LoggerMessage(EventId = 9000, Level = LogLevel.Information, Message = "AUDIT {Category}.{Action} {Outcome} actor={Actor} source={Source} target={Target} detail={Detail}")]
    private static partial void LogEvent(ILogger logger, string category, string action, string outcome, string actor, string? source, string? target, string? detail);
}
