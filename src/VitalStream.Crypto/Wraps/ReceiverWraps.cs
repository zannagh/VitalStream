// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Devices;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// Seals a group's private key to a receiver's X25519 public key: HPKE with <c>info = canon("VS1", "receiver-wrap",
/// user_id, wrap_id, credential_id, key_epoch, group, group_epoch)</c>. Only the receiver's private key, which the server
/// never has, opens it, and a wrap cannot be moved to another row, receiver, group or epoch.
/// </summary>
public static class ReceiverWraps
{
    public const int EncapsulatedKeySize = Vs1Hpke.EncapsulatedKeySize;

    public const int CiphertextSize = WrapAead.KeySize + Vs1Hpke.TagSize;

    private const string Label = "receiver-wrap";

    /// <summary>Seals the group key to the receiver.</summary>
    /// <exception cref="CryptographicException">The public key is malformed or of small order, or the group key cannot be exported.</exception>
    public static HpkeSealed Seal(Key groupKey, byte[] publicKey, WrapHeader header, Guid credentialId, string group, long groupEpoch)
    {
        ArgumentNullException.ThrowIfNull(groupKey);
        if (!DeviceKeys.IsAcceptable(publicKey)
            || !PublicKey.TryImport(KeyAgreementAlgorithm.X25519, publicKey, KeyBlobFormat.RawPublicKey, out var recipient))
        {
            throw new CryptographicException(WrapAead.Failed);
        }

        Span<byte> raw = stackalloc byte[WrapAead.KeySize];
        try
        {
            if (!groupKey.TryExport(KeyBlobFormat.RawPrivateKey, raw, out var written) || written != raw.Length)
            {
                throw new CryptographicException("The group key could not be exported.");
            }

            return Vs1Hpke.Seal(recipient!, Info(header, credentialId, group, groupEpoch), [], raw);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    /// <summary>What the receiver does. The server holds no private key, so only tests call it.</summary>
    internal static Key Open(Key privateKey, WrapHeader header, Guid credentialId, string group, long groupEpoch, HpkeSealed wrap, bool exportable = false)
    {
        var raw = new byte[WrapAead.KeySize];
        Vs1Hpke.Open(privateKey, wrap.EncapsulatedKey, Info(header, credentialId, group, groupEpoch), [], wrap.Ciphertext, raw);
        var parameters = new KeyCreationParameters { ExportPolicy = exportable ? KeyExportPolicies.AllowPlaintextExport : KeyExportPolicies.None };
        return Key.Import(KeyAgreementAlgorithm.X25519, raw, KeyBlobFormat.RawPrivateKey, in parameters);
    }

    private static byte[] Info(WrapHeader header, Guid credentialId, string group, long groupEpoch)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (group is null || !Vs1TypeGroups.Groups.Contains(group))
        {
            throw new ArgumentException("Unknown group.", nameof(group));
        }

        return new CanonicalWriter()
            .Add(Vs1Suite.Name).Add(Label)
            .Add(header.UserId).Add(header.WrapId).Add(credentialId).Add(header.KeyEpoch)
            .AddAscii(group).Add(groupEpoch)
            .ToArray();
    }
}
