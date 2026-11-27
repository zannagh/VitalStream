// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.DataKeys;

/// <summary>A data key sealed to a group key, as stored in <c>data_keys</c>.</summary>
/// <param name="EncapsulatedKey">HPKE <c>enc</c>, 32 bytes.</param>
/// <param name="WrappedKey">HPKE ciphertext of the 32-byte data key plus tag, 48 bytes.</param>
/// <param name="CommitTag">
/// <c>HMAC-SHA256(commit_key, canon("VS1", "commit"))</c> with
/// <c>commit_key = HKDF-SHA256(ikm = data key, salt = none, info = canon("VS1", "commit"))</c>, 32 bytes.
/// </param>
public sealed record SealedDataKey(byte[] EncapsulatedKey, byte[] WrappedKey, byte[] CommitTag)
{
    public override string ToString() => nameof(SealedDataKey);
}
