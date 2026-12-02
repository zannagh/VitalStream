// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Tags and checks what decides where a webhook delivers and with which keys, <c>canon("VS1", "webhook-row", id,
/// user_id, credential_id, url, sealed_signing_key[, created_by])</c>, under a key derived from the instance pepper. A database writer
/// cannot point a hook elsewhere or give it other key material. Progress, state and failures stay outside the tag.
/// </summary>
public sealed class WebhookIntegrity(InstanceKeys instance)
{
    public byte[] Tag(Webhook webhook) => CredentialRowMac.Compute(instance.Pepper, Fields(webhook));

    public bool Verify(Webhook webhook) =>
        webhook.RowMac is { } mac && CredentialRowMac.Matches(instance.Pepper, Fields(webhook), mac);

    public override string ToString() => nameof(WebhookIntegrity);

    private static byte[] Fields(Webhook webhook)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        var writer = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add("webhook-row")
            .Add(webhook.Id)
            .Add(webhook.UserId)
            .Add(webhook.CredentialId)
            .Add(webhook.Url)
            .Add(webhook.SealedSigningKey);
        return (webhook.CreatedBy is { } creator ? writer.Add(creator) : writer).ToArray();
    }
}
