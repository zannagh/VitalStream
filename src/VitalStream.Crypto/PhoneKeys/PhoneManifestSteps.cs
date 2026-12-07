// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>The rules for one manifest. A null clock leaves out the date bound: only a time correction's run does that.</summary>
internal static class PhoneManifestSteps
{
    public static VerifiedManifest FirstUse(byte[] signed, PhoneManifestFirstUse firstUse, DateTimeOffset? now)
    {
        var manifest = VerifySignatures(signed, firstUse.UserId, now);

        // A correction is only ever checked with the run it corrects.
        Require(manifest.Change != KeyChange.TimeCorrection, PhoneManifestRefusal.BadCorrection);
        var fingerprint = SigningKeys.Fingerprint(SigningKeys.PhoneIdentityRole, manifest.IdentityPublicKey);
        Require(fingerprint.AsSpan().SequenceEqual(firstUse.IdentityFingerprint), PhoneManifestRefusal.FingerprintMismatch);
        Require(manifest.KeyEpoch >= firstUse.MinKeyEpoch && manifest.Counter >= firstUse.MinCounter, PhoneManifestRefusal.Rollback);
        return Accept(manifest, signed, KeyHistory.Empty, [], ManifestContent.Nothing, null);
    }

    public static VerifiedManifest Handover(byte[] signed, byte[] oldSigned, ManifestPin oldPin, DateTimeOffset? now)
    {
        var manifest = VerifySignatures(signed, oldPin.UserId, now);
        Require(SHA256.HashData(oldSigned).AsSpan().SequenceEqual(oldPin.ManifestHash), PhoneManifestRefusal.BrokenChain);
        var old = ParseOld(oldSigned);
        RequireNext(manifest, oldPin.Counter, oldPin.ManifestHash);
        Require(
            manifest.Change == KeyChange.Handover && ChangesFrom(manifest, oldPin.IdentityPublicKey, oldPin.KeyEpoch),
            PhoneManifestRefusal.BrokenChain);

        // The old counter follows the server's clock in milliseconds and may lead it by a day: no correction goes below that.
        var floor = oldPin.Counter - (long)PhoneManifestVerifier.MaxClockLead.TotalMilliseconds;
        return Accept(manifest, signed, KeyHistory.Of(old), [], ManifestContent.Of(old), floor);
    }

    public static VerifiedManifest Next(byte[] signed, PhoneManifestPin pin, DateTimeOffset? now)
    {
        var manifest = VerifySignatures(signed, pin.UserId, now);
        RequireNext(manifest, pin.Counter, pin.ManifestHash);
        Require(manifest.Change != KeyChange.TimeCorrection, PhoneManifestRefusal.BadCorrection);
        Require(manifest.SignedAtMs >= pin.SignedAtMs, PhoneManifestRefusal.Rollback);
        var follows = manifest.Change switch
        {
            KeyChange.None => manifest.KeyEpoch == pin.KeyEpoch && manifest.IdentityPublicKey.AsSpan().SequenceEqual(pin.IdentityPublicKey),
            KeyChange.Rotation or KeyChange.RotationForCause => ChangesFrom(manifest, pin.IdentityPublicKey, pin.KeyEpoch),
            _ => false,
        };
        Require(follows, PhoneManifestRefusal.BrokenChain);
        return Accept(manifest, signed, KeyHistory.Of(pin), pin.Recent, ManifestContent.Of(pin), pin.NotBeforeMs);
    }

    /// <summary>Checks signatures, account and place in the chain of a correction; the caller checks what it corrects.</summary>
    public static PhoneManifest Correction(byte[] signed, PhoneManifestPin pin, DateTimeOffset now)
    {
        var manifest = VerifySignatures(signed, pin.UserId, now);
        RequireNext(manifest, pin.Counter, pin.ManifestHash);
        return manifest;
    }

    /// <summary>
    /// Adds the manifest to what is known: <paramref name="recent"/> are the steps it follows, after <paramref name="before"/>;
    /// <paramref name="notBeforeMs"/> is carried on.
    /// </summary>
    public static VerifiedManifest Accept(
        PhoneManifest manifest,
        byte[] signed,
        KeyHistory known,
        IEnumerable<ManifestStep> recent,
        ManifestContent before,
        long? notBeforeMs)
    {
        var history = known.Advance(manifest);
        var times = recent.Append(before.StepTo(manifest)).TakeLast(PhoneManifestCorrections.MaxRun + 1);
        var pin = new PhoneManifestPin(
            manifest.UserId,
            manifest.IdentityPublicKey,
            manifest.KeyEpoch,
            manifest.Counter,
            manifest.SignedAtMs,
            SHA256.HashData(signed),
            manifest.Phones[0],
            history.Groups,
            manifest.Groups,
            manifest.Grants,
            [.. times],
            notBeforeMs,
            history.UsedKeys);
        return new VerifiedManifest(manifest, pin);
    }

    public static bool HasValidCrossSignature(PhoneManifest manifest) =>
        !manifest.ChangesIdentity
        || SigningKeys.Verify(manifest.PreviousIdentityPublicKey, manifest.ToChangeMessage(), manifest.PreviousIdentitySignature);

    public static PhoneManifest VerifySignatures(byte[] signed, Guid userId, DateTimeOffset? now)
    {
        ArgumentNullException.ThrowIfNull(signed);
        var (manifest, body, signature, _) = PhoneManifestCodec.Parse(signed);
        Require(manifest.UserId == userId, PhoneManifestRefusal.WrongUser);
        Require(
            now is null || manifest.SignedAtMs <= (now.Value + PhoneManifestVerifier.MaxClockLead).ToUnixTimeMilliseconds(),
            PhoneManifestRefusal.ClockAhead);
        Require(SigningKeys.Verify(manifest.IdentityPublicKey, body, signature), PhoneManifestRefusal.BadSignature);
        Require(HasValidCrossSignature(manifest), PhoneManifestRefusal.BadCrossSignature);
        return manifest;
    }

    public static void Require(bool condition, PhoneManifestRefusal refusal)
    {
        if (!condition)
        {
            throw new PhoneManifestException(refusal);
        }
    }

    private static void RequireNext(PhoneManifest manifest, long counter, byte[] hash)
    {
        Require(manifest.Counter > counter, PhoneManifestRefusal.Rollback);

        // Counters are at least 1, so the subtraction cannot overflow while "counter + 1" could.
        Require(manifest.Counter - 1 == counter, PhoneManifestRefusal.Gap);
        Require(manifest.PreviousHash.AsSpan().SequenceEqual(hash), PhoneManifestRefusal.BrokenChain);
    }

    private static bool ChangesFrom(PhoneManifest manifest, byte[] identity, long keyEpoch) =>
        manifest.PreviousIdentityPublicKey.AsSpan().SequenceEqual(identity) && manifest.KeyEpoch - 1 == keyEpoch;

    private static KeyManifest ParseOld(byte[] oldSigned)
    {
        try
        {
            return SignedManifest.Parse(oldSigned).Manifest;
        }
        catch (CryptographicException)
        {
            throw new PhoneManifestException(PhoneManifestRefusal.BrokenChain);
        }
    }
}
