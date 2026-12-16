// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Api;

/// <summary>
/// A new secret for a webhook. It would need new wraps, which only the account's phone can make, so every new secret
/// answers <c>409 phone_keys</c>; the body is not read.
/// </summary>
public sealed record ApiWebhookReissue(string? PublicKey, IReadOnlyList<string?>? Groups, Guid CredentialId, IReadOnlyList<AgentWrap>? Wraps)
{
    public override string ToString() => nameof(ApiWebhookReissue);
}
