// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;

namespace VitalStream.Crypto.Keys;

/// <summary>Creates the per-group X25519 keypairs that data keys are sealed to.</summary>
public static class GroupKeys
{
    /// <summary>Creates a group keypair. The private half can be exported so it can be sealed under the root key and wrapped for credentials.</summary>
    public static Key Create()
    {
        var exportable = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        return Key.Create(KeyAgreementAlgorithm.X25519, in exportable);
    }

    /// <summary>Gets the raw 32-byte public key, as stored in <c>group_keys.public_key</c> and listed in the manifest.</summary>
    public static byte[] PublicKeyBytes(Key groupKey)
    {
        ArgumentNullException.ThrowIfNull(groupKey);
        return groupKey.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }
}
