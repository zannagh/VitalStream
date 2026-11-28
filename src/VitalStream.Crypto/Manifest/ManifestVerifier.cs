// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Manifest;

/// <summary>
/// The phone's checks on a manifest (the server runs the same code in tests and the Swift client mirrors it). A
/// manifest is accepted only if it is well formed, names the paired user, is signed by its identity key, carries a
/// valid cross-signature if it has one, and its counter is at most one day ahead of the phone's clock. Against a pin
/// it must then either keep the pinned identity key and key epoch with a higher counter (the same counter only for the
/// identical manifest), or present a new identity key cross-signed by the pinned one, with the next key epoch and a
/// higher counter. A cross-signed rotation marked for cause still needs the owner's confirmation. Everything else (a
/// reset's new key, a rollback, two rotations at once) is refused, and the phone stops uploading until its owner confirms.
/// </summary>
public static class ManifestVerifier
{
    /// <summary>How far a counter may run ahead of the phone's clock; counters follow unix milliseconds (<see cref="ManifestSigner.NextCounter"/>).</summary>
    public static readonly TimeSpan MaxCounterLead = TimeSpan.FromDays(1);

    /// <summary>Checks the manifest at first pairing against the fingerprints from the pairing QR code or confirmed by the user.</summary>
    /// <exception cref="CryptographicException">The manifest is refused. The message names the rule, never key material.</exception>
    public static ManifestCheck VerifyFirstUse(byte[] signedManifest, Guid userId, byte[] identityFingerprint, byte[] queueSigningFingerprint, DateTimeOffset now)
    {
        var manifest = VerifySignatures(signedManifest, userId, now);
        if (!SigningKeys.Fingerprint(SigningKeys.IdentityRole, manifest.IdentityPublicKey).AsSpan().SequenceEqual(identityFingerprint)
            || !SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, manifest.QueueSigningPublicKey).AsSpan().SequenceEqual(queueSigningFingerprint))
        {
            throw new CryptographicException("The manifest's keys do not match the pinned fingerprints.");
        }

        return new ManifestCheck(manifest, PinFor(manifest, signedManifest), ManifestOutcome.Accepted);
    }

    /// <summary>Checks a manifest fetched at sync against the pin of the last accepted one.</summary>
    /// <exception cref="CryptographicException">The manifest is refused. The message names the rule, never key material.</exception>
    public static ManifestCheck Verify(byte[] signedManifest, ManifestPin pin, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var manifest = VerifySignatures(signedManifest, pin.UserId, now);
        var sameIdentity = manifest.IdentityPublicKey.AsSpan().SequenceEqual(pin.IdentityPublicKey);
        if (sameIdentity)
        {
            var replay = manifest.Counter == pin.Counter && SHA256.HashData(signedManifest).AsSpan().SequenceEqual(pin.ManifestHash);
            if (manifest.KeyEpoch != pin.KeyEpoch || (manifest.Counter <= pin.Counter && !replay))
            {
                throw new CryptographicException("The manifest rolls back or changes the key epoch without a new identity key.");
            }

            return new ManifestCheck(manifest, PinFor(manifest, signedManifest), ManifestOutcome.Accepted);
        }

        if (manifest.PreviousIdentityPublicKey is null
            || !manifest.PreviousIdentityPublicKey.AsSpan().SequenceEqual(pin.IdentityPublicKey)
            || manifest.KeyEpoch - 1 != pin.KeyEpoch
            || manifest.Counter <= pin.Counter)
        {
            throw new CryptographicException("The identity key changed without a cross-signature from the pinned key.");
        }

        var outcome = manifest.ForCause ? ManifestOutcome.NeedsConfirmation : ManifestOutcome.IdentityRotated;
        return new ManifestCheck(manifest, PinFor(manifest, signedManifest), outcome);
    }

    private static KeyManifest VerifySignatures(byte[] signedManifest, Guid userId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(signedManifest);
        var (manifest, body, signature) = SignedManifest.Parse(signedManifest);
        if (manifest.UserId != userId)
        {
            throw new CryptographicException("The manifest belongs to another user.");
        }

        if (manifest.Counter > (now + MaxCounterLead).ToUnixTimeMilliseconds())
        {
            throw new CryptographicException("The manifest counter is too far ahead of the clock.");
        }

        if (!SigningKeys.Verify(manifest.IdentityPublicKey, body, signature))
        {
            throw new CryptographicException("The manifest signature is invalid.");
        }

        if (!ManifestSigner.HasValidCrossSignature(manifest))
        {
            throw new CryptographicException("The cross-signature is invalid.");
        }

        return manifest;
    }

    private static ManifestPin PinFor(KeyManifest manifest, byte[] signedManifest) =>
        new(manifest.UserId, manifest.IdentityPublicKey, manifest.KeyEpoch, manifest.Counter, SHA256.HashData(signedManifest));
}
