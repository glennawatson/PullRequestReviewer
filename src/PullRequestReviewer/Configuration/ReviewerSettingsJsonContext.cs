// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.Configuration;

/// <summary>Source-generated JSON serializer context for <see cref="ReviewerSettings"/>.</summary>
[DebuggerDisplay("ReviewerSettingsJsonContext")]
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ReviewerSettings))]
[JsonSerializable(typeof(LocalRepoLocation))]
[JsonSerializable(typeof(List<LocalRepoLocation>))]
[JsonSerializable(typeof(IReadOnlyList<LocalRepoLocation>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
public sealed partial class ReviewerSettingsJsonContext : JsonSerializerContext;
