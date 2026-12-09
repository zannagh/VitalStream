// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Writes;

/// <summary>
/// The messages a write client signs (docs/phone-keys.md, vector <c>vs1/client-write.json</c>):
/// <c>canon("VS1", "client-write", 1, user, credential, idempotency key, "create", type, start, end, value bits, unit, cycle
/// start, signed at)</c>, and for a deletion <c>canon(..., "delete", sample, signed at)</c>.
/// </summary>
internal static class WriteSignature
{
    public static byte[] Create(Guid userId, Guid credentialId, Api.WriteRequest request, long signedAtMs)
    {
        if (!double.IsFinite(request.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Only a finite value can be written.");
        }

        var cycle = request.CycleStart switch { true => "true", false => "false", null => string.Empty };
        return Crypto.Canon.Encode(
            "VS1", "client-write", 1L, userId, credentialId, request.IdempotencyKey, "create", request.Type, request.StartUs,
            request.EndUs, BitConverter.DoubleToInt64Bits(request.Value + 0.0), request.Unit ?? string.Empty, cycle, signedAtMs);
    }

    public static byte[] Delete(Guid userId, Guid credentialId, string idempotencyKey, Guid sampleUuid, long signedAtMs) =>
        Crypto.Canon.Encode("VS1", "client-write", 1L, userId, credentialId, idempotencyKey, "delete", sampleUuid, signedAtMs);

    /// <summary>The idempotency key the server gives a deletion sent without one.</summary>
    public static string DeleteKey(Guid sampleUuid) => "delete:" + sampleUuid.ToString("N");
}
