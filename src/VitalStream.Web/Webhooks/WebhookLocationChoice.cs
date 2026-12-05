// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>Which location records a webhook sends from now on: visit, move and track, and a collect window (0 to 30 minutes, only with track).</summary>
public sealed record WebhookLocationChoice(IReadOnlyList<string?>? LocationEvents, int? CollectMinutes = null)
{
    public override string ToString() => nameof(WebhookLocationChoice);
}
