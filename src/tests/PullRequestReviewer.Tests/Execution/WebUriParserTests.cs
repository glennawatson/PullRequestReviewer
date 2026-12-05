// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using CsCheck;
using PullRequestReviewer.Execution;
using PullRequestReviewer.Tests.TestDoubles;

namespace PullRequestReviewer.Tests.Execution;

/// <summary>Tests for <see cref="WebUriParser"/>.</summary>
[DebuggerDisplay("WebUriParserTests")]
public sealed class WebUriParserTests
{
    /// <summary>Verifies only <c>http://</c> and <c>https://</c> addresses parse, and text that crashes Uri.TryCreate on .NET 10 is refused.</summary>
    /// <param name="text">Input text.</param>
    /// <param name="expected">Whether it parses.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("https://reviews.example.com/a", true)]
    [Arguments("HTTP://proxy:3128", true)]
    [Arguments("ftp://example.com", false)]
    [Arguments("example.com", false)]
    [Arguments("https://", false)]
    [Arguments("\\\\‮\\\\~", false)]
    [Arguments(null, false)]
    public async Task TryParse_AcceptsOnlyWebAddresses(string? text, bool expected)
    {
        var parsed = WebUriParser.TryParse(text, out var uri);

        await Assert.That(parsed).IsEqualTo(expected);
        await Assert.That(uri is not null).IsEqualTo(expected);
    }

    /// <summary>Verifies any text either parses to an absolute web address or is refused, and never throws.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryParse_AnyText_IsWebAddressOrRefused() =>
        await Assert.That(static () => FuzzInputs.Text.Sample(static text =>
            !WebUriParser.TryParse(text, out var uri) || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)).ThrowsNothing();
}
