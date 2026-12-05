// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.Security;

/// <summary>Source-generated JSON metadata for managed WebSocket relay frames.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RelayTunnelMessage))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class RelayTunnelJsonContext : JsonSerializerContext;
