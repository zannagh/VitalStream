// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Webhooks;

/// <summary>The headers of a webhook request.</summary>
public static class WebhookHeaders
{
    /// <summary><c>records</c>, <c>ping</c> or <c>resync</c>.</summary>
    public const string Event = "X-VitalStream-Event";

    /// <summary>The message id; a retry has the same one.</summary>
    public const string Delivery = "X-VitalStream-Delivery";

    /// <summary>When this try was signed, seconds since 1970.</summary>
    public const string Timestamp = "X-VitalStream-Timestamp";

    /// <summary><c>v1=</c> and the HMAC-SHA256 in hex.</summary>
    public const string Signature = "X-VitalStream-Signature";
}
