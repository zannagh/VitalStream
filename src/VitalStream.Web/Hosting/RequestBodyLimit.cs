// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http.Features;

namespace VitalStream.Web.Hosting;

/// <summary>A per-request body limit, set before anything reads the body.</summary>
public static class RequestBodyLimit
{
    /// <summary>
    /// False when the declared length is above <paramref name="limit"/> (answer 413); otherwise a chunked body is cut off
    /// at the limit by the server.
    /// </summary>
    public static bool TryApply(HttpContext http, long limit)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (http.Request.ContentLength > limit)
        {
            return false;
        }

        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = limit;
        }

        return true;
    }
}
