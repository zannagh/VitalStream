// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;

namespace VitalStream.Client;

/// <summary>A change cursor older than the 30 days deletions are kept (410). Start again without a cursor.</summary>
public sealed class ChangeCursorExpiredException : VitalStreamApiException
{
    public ChangeCursorExpiredException()
        : base(HttpStatusCode.Gone, "The change cursor expired; start again without one.")
    {
    }

    public ChangeCursorExpiredException(string message)
        : base(HttpStatusCode.Gone, message)
    {
    }

    public ChangeCursorExpiredException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
