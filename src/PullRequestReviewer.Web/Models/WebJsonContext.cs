// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Web.Models;

/// <summary>Source-generated JSON context for <c>PullRequestReviewer.Web</c> Minimal API endpoints.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PullRequestTarget))]
[JsonSerializable(typeof(ReviewTriggerResponse))]
[JsonSerializable(typeof(AdminStatusResponse))]
internal sealed partial class WebJsonContext : JsonSerializerContext;
