// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>A webhook just made or given a new secret. The secret is in this answer only.</summary>
public sealed record CreatedWebhookView(Guid Id, string Secret, DateTimeOffset? ExpiresAt)
{
    public override string ToString() => nameof(CreatedWebhookView);
}
