// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>One webhook of the list; never its secret or key material. <see cref="CreatedByKey"/> names the management key
/// that made it, or is null for the owner. State: active, paused, failing, stopped, expired or tampered.
/// <c>locationEvents</c> (visit, move, track, workout) and <c>collectMinutes</c> say which location records it sends;
/// null and 0 without the location group. <c>waitingFor</c> is <c>context-unconfirmed</c> while an active webhook with the
/// location or device group sends no records because the server cannot confirm context data; else null. <c>pausedFor</c>
/// (<c>move</c> or <c>key-change</c>) and <c>pausedAt</c> while it waits for the phone's re-approval: it keeps what comes
/// for 7 days from then, and stops after.</summary>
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
    DateTimeOffset? ExpiresAt,
    IReadOnlyList<string>? LocationEvents = null,
    int CollectMinutes = 0,
    string? WaitingFor = null,
    DateTimeOffset? PausedAt = null,
    string? PausedFor = null)
{
    public const string ContextUnconfirmed = "context-unconfirmed";

    public override string ToString() => nameof(WebhookView);
}
