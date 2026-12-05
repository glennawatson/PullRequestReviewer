// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Sets how many cases each fuzz property tries, once for the whole test run.</summary>
public static class FuzzCaseCountHooks
{
    /// <summary>Cases tried for each property, up from CsCheck's default of 100.</summary>
    private const long CasesPerProperty = 5_000;

    /// <summary>Raises the case count before any test runs.</summary>
    [Before(Assembly)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void UseMoreCases() => Check.Iter = CasesPerProperty;
}
