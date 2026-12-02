// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>One counter of one time window. Kept apart from webhooks and their log, so deleting those resets nothing.</summary>
public sealed class WebhookUsage
{
    public Guid UserId { get; set; }

    public WebhookMeter Meter { get; set; }

    /// <summary>Gets or sets the webhook it counts for; empty for the whole account.</summary>
    public Guid Scope { get; set; }

    public DateTimeOffset WindowStart { get; set; }

    public long Used { get; set; }
}
