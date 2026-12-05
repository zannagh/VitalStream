// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Webhooks;

/// <summary>The values of a webhook message's <c>event</c>.</summary>
public static class WebhookEvents
{
    /// <summary>Stored and deleted records.</summary>
    public const string Records = "records";

    /// <summary>A test; no keys and no records.</summary>
    public const string Ping = "ping";

    /// <summary>Deletions may have been missed: drop every record this webhook sent, they all come again.</summary>
    public const string Resync = "resync";
}
