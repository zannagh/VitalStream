// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// Signs phone manifests. Phones do this; here it exists only so the tests can check that both languages produce the
/// same bytes. The server holds no identity key of an account in this format.
/// </summary>
internal static class PhoneManifestSigner
{
    /// <exception cref="CryptographicException">The manifest breaks a rule, or the keys do not belong to it.</exception>
    public static byte[] Sign(PhoneManifest manifest, Key identityKey, Key? previousIdentityKey = null)
    {
        var signed = manifest;
        if (previousIdentityKey is not null)
        {
            signed = manifest with
            {
                PreviousIdentityPublicKey = SigningKeys.PublicKeyBytes(previousIdentityKey),
            };
            signed = signed with { PreviousIdentitySignature = SigningKeys.Algorithm.Sign(previousIdentityKey, signed.ToChangeMessage()) };
        }

        var body = signed.ToBody();
        var ownKey = SigningKeys.PublicKeyBytes(identityKey).AsSpan().SequenceEqual(signed.IdentityPublicKey);
        return ownKey && PhoneManifestVerifier.HasValidCrossSignature(signed)
            ? PhoneManifestCodec.Encode(body, SigningKeys.Algorithm.Sign(identityKey, body))
            : throw new CryptographicException("The manifest does not belong to the key.");
    }
}
