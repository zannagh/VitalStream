// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>What the owner asks for, with the receiver's X25519 public key (base64); nothing is preselected, and without <see cref="ExpiresInDays"/> it does not expire. Location and device
/// data must also be named in <see cref="ConfirmedGroups"/>, as for an API key. With the location group,
/// <see cref="LocationEvents"/> picks visit, move, track and workout (visit, move and workout when left out), and
/// <see cref="CollectMinutes"/> (0 to 30, only with track) how long records are collected before a message goes.</summary>
public sealed record WebhookRequest(
    string? Name,
    string? Url,
    string? PublicKey,
    IReadOnlyList<string?>? Groups,
    int? ExpiresInDays = null,
    IReadOnlyList<string?>? ConfirmedGroups = null,
    IReadOnlyList<string?>? LocationEvents = null,
    int? CollectMinutes = null)
{
    public override string ToString() => nameof(WebhookRequest);
}
