// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>A new secret, and a new receiver key if <see cref="PublicKey"/> is given.</summary>
public sealed record WebhookRotation(string? PublicKey)
{
    public override string ToString() => nameof(WebhookRotation);
}
