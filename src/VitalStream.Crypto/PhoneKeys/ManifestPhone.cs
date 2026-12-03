// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>A phone that holds the keys: its X25519 key for content sealed to it and its Ed25519 upload-signing key.</summary>
public sealed record ManifestPhone(Guid PhoneId, byte[] SealingPublicKey, byte[] UploadPublicKey)
{
    public override string ToString() => nameof(ManifestPhone);
}
