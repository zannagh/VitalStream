// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Api;

/// <summary>
/// A webhook to make. With the location group, <c>locationEvents</c> picks visit, move, track and workout (visit, move and
/// workout when left out) and <c>collectMinutes</c> (0 to 30, only with track) how long records are collected before a
/// message goes. The account's phone holds the keys (<c>awaitsPhone</c>): no wraps are sent (any answer
/// <c>409 phone_keys</c>) and the server picks the key's id; a given <c>credentialId</c> is ignored.
/// </summary>
public sealed record ApiWebhookCreate(
    string? Name,
    string? Url,
    string? PublicKey,
    IReadOnlyList<string?>? Groups,
    int? ExpiresInDays,
    Guid CredentialId,
    IReadOnlyList<AgentWrap>? Wraps,
    IReadOnlyList<string?>? LocationEvents = null,
    int? CollectMinutes = null)
{
    public override string ToString() => nameof(ApiWebhookCreate);
}
