// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Api;

/// <summary>
/// A webhook to make. The agent picks <c>credentialId</c> and the wrap ids (new random ids), and seals every epoch of each
/// group's key (from <c>GET /api/v1/webhooks/keys</c>) to the receiver's public key itself.
/// </summary>
public sealed record ApiWebhookCreate(
    string? Name,
    string? Url,
    string? PublicKey,
    IReadOnlyList<string?>? Groups,
    int? ExpiresInDays,
    Guid CredentialId,
    IReadOnlyList<AgentWrap>? Wraps)
{
    public override string ToString() => nameof(ApiWebhookCreate);
}
