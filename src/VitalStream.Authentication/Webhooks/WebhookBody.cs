// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Writes a delivery's JSON body: the records exactly as stored (sealed), the sealed data keys they need, and the hook's
/// wraps of the group keys those need. Nothing here is opened. The format is described in <c>docs/webhooks.md</c>.
/// </summary>
internal static class WebhookBody
{
    public const int Version = 1;

    /// <summary>A body without records: a ping or a resync.</summary>
    public static byte[] Bare(Webhook webhook, WebhookDelivery delivery) => Write(json => Head(json, webhook, delivery));

    public static string NameOf(WebhookEvent value) => value.ToString().ToLowerInvariant();

    public static byte[] Records(
        Webhook webhook, WebhookDelivery delivery, ApiCredential credential, IReadOnlyList<KeyWrap> wraps, IReadOnlyList<DataKey> dataKeys, IReadOnlyList<ReadRow> rows) =>
        Write(json =>
        {
            Head(json, webhook, delivery);
            json.WriteStartObject("keys");
            json.WriteString("userId", credential.UserId);
            json.WriteString("credentialId", credential.Id);
            json.WriteNumber("keyEpoch", credential.KeyEpoch);
            json.WriteBase64String("accessNonce", credential.AccessWrapNonce);
            json.WriteBase64String("accessCiphertext", credential.AccessWrapCiphertext);
            Array(json, "groups", wraps, Wrap);
            Array(json, "dataKeys", dataKeys, Key);
            json.WriteEndObject();
            Array(json, "records", rows, Record);
        });

    private static byte[] Write(Action<Utf8JsonWriter> content)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            content(json);
            json.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void Head(Utf8JsonWriter json, Webhook webhook, WebhookDelivery delivery)
    {
        json.WriteNumber("version", Version);
        json.WriteString("event", NameOf(delivery.Event));
        json.WriteString("webhookId", webhook.Id);
        json.WriteString("deliveryId", delivery.Id);
    }

    private static void Array<T>(Utf8JsonWriter json, string name, IReadOnlyList<T> items, Action<Utf8JsonWriter, T> write)
    {
        json.WriteStartArray(name);
        foreach (var item in items)
        {
            json.WriteStartObject();
            write(json, item);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void Wrap(Utf8JsonWriter json, KeyWrap wrap)
    {
        json.WriteString("wrapId", wrap.Id);
        json.WriteString("group", TypeGroupNames.NameOf(wrap.Group!.Value));
        json.WriteNumber("groupEpoch", wrap.GroupEpoch!.Value);
        json.WriteBase64String("nonce", wrap.Nonce);
        json.WriteBase64String("ciphertext", wrap.Ciphertext);
    }

    private static void Key(Utf8JsonWriter json, DataKey key)
    {
        json.WriteString("id", key.Id);
        json.WriteString("group", TypeGroupNames.NameOf(key.Group));
        json.WriteNumber("groupEpoch", key.GroupEpoch);
        json.WriteBase64String("enc", key.HpkeEnc);
        json.WriteBase64String("wrapped", key.WrappedDek);
        json.WriteBase64String("commitTag", key.CommitTag);
    }

    private static void Record(Utf8JsonWriter json, ReadRow row)
    {
        json.WriteString("change", row.Deleted ? "deleted" : "stored");
        json.WriteNumber("seq", row.ChangeSeq);
        json.WriteString("uuid", row.Uuid);
        json.WriteString("type", row.Type);
        json.WriteString("group", TypeGroupNames.NameOf(row.Group));
        if (row.Deleted)
        {
            return;
        }

        json.WriteNumber("startUs", row.StartUs);
        json.WriteNumber("endUs", row.EndUs);
        json.WriteString("sourceId", row.SourceId);
        json.WriteNumber("payloadVersion", row.PayloadVersion);
        json.WriteString("dataKeyId", row.DataKeyId);
        if (row.Nonce is { } nonce && row.Ciphertext is { } ciphertext)
        {
            json.WriteBase64String("nonce", nonce);
            json.WriteBase64String("ciphertext", ciphertext);
        }
    }
}
