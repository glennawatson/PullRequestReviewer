// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace PullRequestReviewer.Configuration;

/// <summary>When the container engine downloads the agent image before a review.</summary>
public enum ContainerPullPolicy
{
    /// <summary>Use the engine's own rule; no option is passed.</summary>
    EngineDefault = 0,

    /// <summary>Download only when the image is not on this machine.</summary>
    Missing = 1,

    /// <summary>Check the registry for a newer image before every review.</summary>
    Always = 2,

    /// <summary>Never download; the image must already be on this machine.</summary>
    Never = 3,
}
