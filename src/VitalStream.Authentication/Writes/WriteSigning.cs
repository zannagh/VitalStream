// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Devices;
using VitalStream.Crypto.Writes;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// Seals a queued write's payload to its device and signs the item with the queue-signing key
/// (<see cref="WriteItemSigner"/>), so the phone can tell it came from this server unchanged. The payload hash is over
/// the sealed bytes, never over the plaintext.
/// </summary>
public sealed class WriteSigning(InstanceKeys instance)
{
    /// <summary>Fills the payload, its hash and the signature of <paramref name="write"/>.</summary>
    public void SealAndSign(QueuedWrite write, byte[] devicePublicKey, byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(write);
        try
        {
            var sealedPayload = DeviceSeal.Seal(devicePublicKey, new DeviceSealContext(write.UserId, write.DeviceId, write.Id), payload);
            write.HpkeEnc = sealedPayload.EncapsulatedKey;
            write.PayloadCiphertext = sealedPayload.Ciphertext;
            write.PayloadHash = WriteItemSigner.PayloadHash(write.HpkeEnc, write.PayloadCiphertext);
            write.Signature = WriteItemSigner.Sign(instance.QueueSigningKey, ToItem(write));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    public bool Verify(QueuedWrite write) => WriteItemSigner.Verify(instance.QueueSigningPublicKey, ToItem(write), write.Signature);

    public override string ToString() => nameof(WriteSigning);

    /// <summary>The signed fields of a stored write.</summary>
    public static WriteItem ToItem(QueuedWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        return new WriteItem(
            write.Id,
            write.UserId,
            write.DeviceId,
            write.CredentialId,
            Operation(write.Operation),
            write.Type,
            write.Tier == WriteTier.Restricted ? WriteItemSigner.Restricted : WriteItemSigner.Standard,
            Confirmation(write.Confirmation),
            write.PayloadHash,
            write.ExpiresAt.ToUnixTimeMilliseconds());
    }

    public static string Operation(WriteOperation operation) => operation == WriteOperation.Delete ? WriteItemSigner.Delete : WriteItemSigner.Create;

    public static string Confirmation(ConfirmationMode mode) => mode switch
    {
        ConfirmationMode.Auto => WriteItemSigner.Auto,
        ConfirmationMode.FirstUse => WriteItemSigner.FirstUse,
        _ => WriteItemSigner.Every,
    };
}
