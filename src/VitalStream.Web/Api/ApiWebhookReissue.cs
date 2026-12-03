// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Api;

/// <summary>
/// A new secret for a webhook, for the same groups or for <c>groups</c>, with every epoch of their keys sealed again by the
/// agent to <c>publicKey</c> (the current one is in the webhook's listing).
/// </summary>
public sealed record ApiWebhookReissue(string? PublicKey, IReadOnlyList<string?>? Groups, Guid CredentialId, IReadOnlyList<AgentWrap>? Wraps)
{
    public override string ToString() => nameof(ApiWebhookReissue);
}
