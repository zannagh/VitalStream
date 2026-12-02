// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>One webhook of the list; never its secret or key material. <see cref="CreatedByKey"/> names the management key
/// that made it, or is null for the owner. State: active, paused, failing, stopped, expired or tampered.</summary>
public sealed record WebhookView(
    Guid Id,
    string Name,
    string Url,
    byte[]? PublicKey,
    IReadOnlyList<string> Groups,
    string? CreatedByKey,
    string State,
    int ConsecutiveFailures,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSuccessAt,
    DateTimeOffset? ExpiresAt)
{
    public override string ToString() => nameof(WebhookView);
}
