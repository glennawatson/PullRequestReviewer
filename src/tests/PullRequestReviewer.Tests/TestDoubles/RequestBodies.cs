// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Puts a body on a hand-built test server request so every reader, including Minimal API binding, sees it.</summary>
internal static class RequestBodies
{
    /// <summary>Sets the request body, its length and type, and a body pipe over it, since JSON binding reads the pipe.</summary>
    /// <param name="request">Request.</param>
    /// <param name="contentType">Content type.</param>
    /// <param name="text">Body text.</param>
    internal static void Set(HttpRequest request, string contentType, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        request.ContentType = contentType;
        request.ContentLength = bytes.Length;
        request.Body = new MemoryStream(bytes);
        request.HttpContext.Features.Set<IRequestBodyPipeFeature>(new RequestBodyPipeFeature(request.HttpContext));
        request.HttpContext.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
    }

    /// <summary>Tells Minimal API binding that the hand-built request carries a body.</summary>
    private sealed class HasBody : IHttpRequestBodyDetectionFeature
    {
        /// <inheritdoc />
        public bool CanHaveBody => true;
    }
}
