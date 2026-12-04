// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// A keyed fingerprint of a write request, <c>HMAC(pepper-derived key, canon("VS1", "write-request", credential_id,
/// idempotency_key, op, type, start_us, end_us, value bits, unit[, "cycle_start", true|false]))</c>, stored with the write so that the same
/// idempotency key can be told apart from a different request. A plain hash would let anyone holding the database guess
/// the low-entropy health value; the key is not in the database. The fields begin with their own label, so the tag can
/// never pass as a credential row tag made under the same key.
/// </summary>
public sealed class WriteRequestMac(InstanceKeys instance)
{
    private const string Label = "write-request";

    public byte[] ForCreate(Guid credentialId, WriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var fields = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Label)
            .Add(credentialId)
            .Add(request.IdempotencyKey)
            .Add("create")
            .Add(request.Type)
            .Add(request.StartUs)
            .Add(request.EndUs)
            .Add(BitConverter.DoubleToInt64Bits(request.Value + 0.0))
            .Add(request.Unit ?? string.Empty);

        // Only when present, so the tags of requests stored before the field stay as they were.
        if (request.CycleStart is { } cycleStart)
        {
            fields.Add("cycle_start").Add(cycleStart ? "true" : "false");
        }

        return CredentialRowMac.Compute(instance.Pepper, fields.ToArray());
    }

    public byte[] ForDelete(Guid credentialId, string idempotencyKey, Guid sampleUuid) =>
        CredentialRowMac.Compute(instance.Pepper, new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Label)
            .Add(credentialId)
            .Add(idempotencyKey)
            .Add("delete")
            .Add(sampleUuid)
            .ToArray());

    public override string ToString() => nameof(WriteRequestMac);
}
