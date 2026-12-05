// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using PullRequestReviewer.Security;

namespace PullRequestReviewer.Tests.Security;

/// <summary>Tests for <see cref="SecurityAuditLog"/>.</summary>
[DebuggerDisplay("SecurityAuditLogTests")]
public sealed class SecurityAuditLogTests
{
    /// <summary>Longest field kept, before the ellipsis.</summary>
    private const int MaxFieldChars = 300;

    /// <summary>Verifies control characters become spaces so an entry cannot forge a new log line, long fields are cut, and blank fields stay as they are.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Record_CleansAndCapsFields()
    {
        using var log = new SecurityAuditLog(TimeProvider.System);

        var entry = log.Record("auth", "sign_in", "denied", "guest\n{\"forged\":1}", source: null, target: string.Empty, new('x', MaxFieldChars + 1));

        await Assert.That(entry.Actor).IsEqualTo("guest {\"forged\":1}");
        await Assert.That(entry.Source).IsNull();
        await Assert.That(entry.Target).IsEmpty();
        await Assert.That(entry.Detail!.Length).IsEqualTo(MaxFieldChars + 1);
        await Assert.That(entry.Detail).EndsWith("…");
    }

    /// <summary>Verifies entries are still returned after dispose, and disposing twice is safe.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Record_AfterDispose_StillReturnsEntry()
    {
        var log = new SecurityAuditLog(TimeProvider.System);
        log.Dispose();
        log.Dispose();

        await Assert.That(log.Record("auth", "sign_out", "info", "owner", null, null, null).Action).IsEqualTo("sign_out");
    }
}
