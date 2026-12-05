// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Webhooks;

/// <summary>Why a webhook request was refused.</summary>
public enum WebhookRejection
{
    /// <summary>A header is missing or malformed, or the body is not a message.</summary>
    Malformed,

    /// <summary>The signature does not match: the request did not come from VitalStream, or the body changed.</summary>
    WrongSignature,

    /// <summary>The timestamp is more than five minutes off.</summary>
    Stale,
}
