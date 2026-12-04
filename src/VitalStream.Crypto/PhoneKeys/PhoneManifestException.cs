// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>A refused manifest. It names the rule, never key material.</summary>
public sealed class PhoneManifestException(PhoneManifestRefusal refusal)
    : CryptographicException($"The phone-signed manifest was refused: {refusal}.")
{
    public PhoneManifestRefusal Refusal { get; } = refusal;
}
