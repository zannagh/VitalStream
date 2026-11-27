// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Manifest;

/// <summary>
/// The phone's checks on a manifest (the server runs the same code in tests and the Swift client mirrors it). A
/// manifest is accepted only if it is well formed, names the paired user, is signed by its identity key and carries a
/// valid cross-signature if it has one. Against a pin it must then either keep the pinned identity key and key epoch
/// with a higher counter (the same counter only for the identical manifest), or present a new identity key
/// cross-signed by the pinned one, with a higher key epoch and counter. Everything else (a reset's new key, a rollback,
/// two rotations at once) is refused, and the phone stops uploading until its owner confirms.
/// </summary>
public static class ManifestVerifier
{
    /// <summary>Checks the manifest at first pairing against the fingerprints from the pairing QR code or confirmed by the user.</summary>
    /// <exception cref="CryptographicException">The manifest is refused. The message names the rule, never key material.</exception>
    public static ManifestCheck VerifyFirstUse(byte[] signedManifest, Guid userId, byte[] identityFingerprint, byte[] queueSigningFingerprint)
    {
        var manifest = VerifySignatures(signedManifest, userId);
        if (!SigningKeys.Fingerprint(SigningKeys.IdentityRole, manifest.IdentityPublicKey).AsSpan().SequenceEqual(identityFingerprint)
            || !SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, manifest.QueueSigningPublicKey).AsSpan().SequenceEqual(queueSigningFingerprint))
        {
            throw new CryptographicException("The manifest's keys do not match the pinned fingerprints.");
        }

        return new ManifestCheck(manifest, PinFor(manifest, signedManifest), IdentityRotated: false);
    }

    /// <summary>Checks a manifest fetched at sync against the pin of the last accepted one.</summary>
    /// <exception cref="CryptographicException">The manifest is refused. The message names the rule, never key material.</exception>
    public static ManifestCheck Verify(byte[] signedManifest, ManifestPin pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var manifest = VerifySignatures(signedManifest, pin.UserId);
        var sameIdentity = manifest.IdentityPublicKey.AsSpan().SequenceEqual(pin.IdentityPublicKey);
        if (sameIdentity)
        {
            var replay = manifest.Counter == pin.Counter && SHA256.HashData(signedManifest).AsSpan().SequenceEqual(pin.ManifestHash);
            if (manifest.KeyEpoch != pin.KeyEpoch || (manifest.Counter <= pin.Counter && !replay))
            {
                throw new CryptographicException("The manifest rolls back or changes the key epoch without a new identity key.");
            }

            return new ManifestCheck(manifest, PinFor(manifest, signedManifest), IdentityRotated: false);
        }

        if (manifest.PreviousIdentityPublicKey is null
            || !manifest.PreviousIdentityPublicKey.AsSpan().SequenceEqual(pin.IdentityPublicKey)
            || manifest.KeyEpoch <= pin.KeyEpoch
            || manifest.Counter <= pin.Counter)
        {
            throw new CryptographicException("The identity key changed without a cross-signature from the pinned key.");
        }

        return new ManifestCheck(manifest, PinFor(manifest, signedManifest), IdentityRotated: true);
    }

    private static KeyManifest VerifySignatures(byte[] signedManifest, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(signedManifest);
        var (manifest, body, signature) = SignedManifest.Parse(signedManifest);
        if (manifest.UserId != userId)
        {
            throw new CryptographicException("The manifest belongs to another user.");
        }

        if (!SigningKeys.Verify(manifest.IdentityPublicKey, body, signature))
        {
            throw new CryptographicException("The manifest signature is invalid.");
        }

        if (manifest.PreviousIdentityPublicKey is not null
            && !SigningKeys.Verify(
                manifest.PreviousIdentityPublicKey,
                ManifestSigner.RotationMessage(manifest.UserId, manifest.PreviousIdentityPublicKey, manifest.IdentityPublicKey, manifest.KeyEpoch),
                manifest.PreviousIdentitySignature))
        {
            throw new CryptographicException("The cross-signature is invalid.");
        }

        return manifest;
    }

    private static ManifestPin PinFor(KeyManifest manifest, byte[] signedManifest) =>
        new(manifest.UserId, manifest.IdentityPublicKey, manifest.KeyEpoch, manifest.Counter, SHA256.HashData(signedManifest));
}
