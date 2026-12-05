// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using CsCheck;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Security;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests for invite sign-in and the check on what a review may post.</summary>
[DebuggerDisplay("SecurityFuzzTests")]
public sealed class SecurityFuzzTests : IDisposable
{
    /// <summary>Characters either side of the posting limit to try.</summary>
    private const int LimitMargin = 10;

    /// <summary>Invite gate with one live invite and session.</summary>
    private readonly InviteGate _inviteGate = new(TimeProvider.System);

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _inviteGate.Dispose();

    /// <summary>Verifies no guessed invite or session token ever signs in while a real invite exists; random text never matches its 256-bit secret.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InviteGate_GuessedTokens_NeverSignIn()
    {
        var (_, secret) = _inviteGate.MintInvite("alice", lifetime: null);
        _ = _inviteGate.TryRedeemInvite(secret, out _, out _);

        await Assert.That(() => FuzzInputs.Text.Sample(token =>
            (!_inviteGate.TryRedeemInvite(token, out _, out _) && !_inviteGate.TryValidateSession(token, out _) && !_inviteGate.IsSessionActive(token)))).ThrowsNothing();
    }

    /// <summary>Verifies a posted review never exceeds GitHub's limit and always starts with the automated-review note.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_AnyOutput_FitsAndIsLabelled() =>
        await Assert.That(static () => Gen.Select(FuzzInputs.Text, Gen.String[ReviewBodyGuard.MaxBodyChars - LimitMargin, ReviewBodyGuard.MaxBodyChars + LimitMargin].Null(), FuzzInputs.Text).Sample(
            static (output, longOutput, requester) =>
            {
                foreach (var candidate in new[] { output, longOutput })
                {
                    try
                    {
                        var body = ReviewBodyGuard.BuildPostableBody(candidate, string.IsNullOrWhiteSpace(requester) ? "owner" : requester, "Claude Code");
                        if (body.Length > ReviewBodyGuard.MaxBodyChars || !body.StartsWith("> Automated review by Claude Code", StringComparison.Ordinal))
                        {
                            return false;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // Empty output, or output that looks like a credential, is never posted.
                    }
                }

                return true;
            })).ThrowsNothing();

    /// <summary>Verifies a review holding a token-shaped secret anywhere in it is never posted.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuildPostableBody_EmbeddedToken_IsRefused() =>
        await Assert.That(static () => Gen.Select(Gen.String.AlphaNumeric, Gen.OneOf("ghp_", "github_pat_", "sk-ant-", "AKIA"), Gen.String[Gen.Char.AlphaNumeric, 16, 40], Gen.String.AlphaNumeric)
            .Sample(static (before, prefix, body, after) =>
            {
                try
                {
                    _ = ReviewBodyGuard.BuildPostableBody($"{before} {prefix}{body} {after}", "owner", "Claude Code");
                    return false;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            })).ThrowsNothing();
}
