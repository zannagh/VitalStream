// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;

namespace VitalStream.Client;

/// <summary>An answer other than success. The message names the method, the path and the status, never a credential.</summary>
public class VitalStreamApiException : Exception
{
    public VitalStreamApiException()
    {
    }

    public VitalStreamApiException(string message)
        : base(message)
    {
    }

    public VitalStreamApiException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public VitalStreamApiException(HttpStatusCode status, string message)
        : base(message)
    {
        StatusCode = status;
    }

    public VitalStreamApiException(HttpStatusCode status, string message, Exception innerException)
        : base(message, innerException)
    {
        StatusCode = status;
    }

    /// <summary>Gets the answer's status; 0 when there was none (network failure, or a redirect, which is refused). 401: the credential ended, do not retry. 429: still limited after the retries.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>Gets a value indicating whether the answer had no body, as the API's own 404 has.</summary>
    internal bool EmptyBody { get; init; }
}
