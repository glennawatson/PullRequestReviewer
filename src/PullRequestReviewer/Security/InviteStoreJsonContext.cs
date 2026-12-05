// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PullRequestReviewer.Security;

/// <summary>Source-generated JSON context for <see cref="PersistedInviteStore"/>.</summary>
[DebuggerDisplay("InviteStoreJsonContext")]
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PersistedInviteStore))]
internal sealed partial class InviteStoreJsonContext : JsonSerializerContext;
