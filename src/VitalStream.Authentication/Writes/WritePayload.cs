// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Payload;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The plaintext of a queued write as the phone opens it: versioned JSON with the write id (the phone's HealthKit sync
/// identifier), the operation, the type, the times, value and unit (for a delete: the target sample), and the consumer's name and credential id (written
/// into HealthKit metadata), padded to 64-byte buckets like sample payloads, so the sealed size says little about the
/// value. Only the phone it is sealed to can open it.
/// </summary>
public static class WritePayload
{
    public const int Version = 1;

    public static byte[] ForCreate(Guid writeId, ApiCredential credential, WriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(request);
        return Padded(writer =>
        {
            Common(writer, writeId, "create", request.Type, credential, request.IdempotencyKey);
            writer.WriteNumber("startUs", request.StartUs);
            writer.WriteNumber("endUs", request.EndUs);
            writer.WriteNumber("value", request.Value);
            if (request.Unit is not null)
            {
                writer.WriteString("unit", request.Unit);
            }

            if (request.CycleStart is { } cycleStart)
            {
                // 0 or 1: "true" and "false" differ in length, which the padded size could give away.
                writer.WriteNumber("cycleStart", cycleStart ? 1 : 0);
            }
        });
    }

    public static byte[] ForDelete(Guid writeId, ApiCredential credential, string type, Guid sampleUuid, string idempotencyKey)
    {
        ArgumentNullException.ThrowIfNull(credential);
        return Padded(writer =>
        {
            Common(writer, writeId, "delete", type, credential, idempotencyKey);
            writer.WriteString("sampleUuid", sampleUuid);
        });
    }

    // The idempotency key is in every payload: on an account whose phone holds the keys the client's signature covers it,
    // and the phone rebuilds the signed message from what it decrypts.
    private static void Common(Utf8JsonWriter writer, Guid writeId, string operation, string type, ApiCredential credential, string idempotencyKey)
    {
        writer.WriteNumber("v", Version);
        writer.WriteString("idempotencyKey", idempotencyKey);
        writer.WriteString("writeId", writeId);
        writer.WriteString("op", operation);
        writer.WriteString("type", type);
        writer.WriteString("consumer", credential.Name);
        writer.WriteString("credentialId", credential.Id);
    }

    private static byte[] Padded(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        var plain = stream.ToArray();
        var padded = new byte[PayloadPadding.PaddedLength(plain.Length)];
        PayloadPadding.Pad(plain, padded);
        return padded;
    }
}
