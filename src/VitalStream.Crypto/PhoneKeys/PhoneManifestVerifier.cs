// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// Checks a phone-signed manifest. Each one must follow directly from the pinned one: next counter, hash of the one
/// before, same identity key or a change the old key signed. The old format is never accepted here.
/// </summary>
public static class PhoneManifestVerifier
{
    /// <summary>How far the signing time may run ahead of the clock.</summary>
    public static readonly TimeSpan MaxClockLead = TimeSpan.FromDays(1);

    /// <summary>Checks the manifest of a client without a pin, against what the phone or the recovery kit showed.</summary>
    /// <exception cref="PhoneManifestException">The manifest is refused.</exception>
    public static PhoneManifestCheck VerifyFirstUse(byte[] signed, PhoneManifestFirstUse firstUse, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(firstUse);
        var manifest = VerifySignatures(signed, firstUse.UserId, now);
        var fingerprint = SigningKeys.Fingerprint(SigningKeys.PhoneIdentityRole, manifest.IdentityPublicKey);
        Require(fingerprint.AsSpan().SequenceEqual(firstUse.IdentityFingerprint), PhoneManifestRefusal.FingerprintMismatch);
        Require(manifest.KeyEpoch >= firstUse.MinKeyEpoch && manifest.Counter >= firstUse.MinCounter, PhoneManifestRefusal.Rollback);
        return Checked(manifest, signed, [], ManifestOutcome.Accepted);
    }

    /// <summary>Checks a manifest against the pin of the last accepted one.</summary>
    /// <exception cref="PhoneManifestException">The manifest is refused.</exception>
    public static PhoneManifestCheck Verify(byte[] signed, PhoneManifestPin pin, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var manifest = VerifySignatures(signed, pin.UserId, now);
        if (SHA256.HashData(signed).AsSpan().SequenceEqual(pin.ManifestHash))
        {
            return new PhoneManifestCheck(manifest, pin, ManifestOutcome.Accepted);
        }

        RequireNext(manifest, pin.Counter, pin.ManifestHash);
        Require(manifest.SignedAtMs >= pin.SignedAtMs, PhoneManifestRefusal.Rollback);
        var follows = manifest.Change switch
        {
            KeyChange.None => manifest.KeyEpoch == pin.KeyEpoch && manifest.IdentityPublicKey.AsSpan().SequenceEqual(pin.IdentityPublicKey),
            KeyChange.Rotation or KeyChange.RotationForCause => ChangesFrom(manifest, pin.IdentityPublicKey, pin.KeyEpoch),
            _ => false,
        };
        Require(follows, PhoneManifestRefusal.BrokenChain);
        return Checked(manifest, signed, pin.Groups, OutcomeOf(manifest.Change));
    }

    /// <summary>
    /// Checks the one step from server keys to phone keys. The server held the old identity key, so its signature alone
    /// proves little: the result always needs the owner's confirmation.
    /// </summary>
    /// <param name="signed">The phone-signed manifest.</param>
    /// <param name="oldSigned">The last manifest in the old format, the one <paramref name="oldPin"/> was made from.</param>
    /// <param name="oldPin">The pin of the last manifest in the old format.</param>
    /// <param name="now">The time now.</param>
    /// <exception cref="PhoneManifestException">The manifest is refused.</exception>
    public static PhoneManifestCheck VerifyHandover(byte[] signed, byte[] oldSigned, ManifestPin oldPin, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(oldSigned);
        ArgumentNullException.ThrowIfNull(oldPin);
        var manifest = VerifySignatures(signed, oldPin.UserId, now);
        Require(SHA256.HashData(oldSigned).AsSpan().SequenceEqual(oldPin.ManifestHash), PhoneManifestRefusal.BrokenChain);
        var old = ParseOld(oldSigned);
        RequireNext(manifest, oldPin.Counter, oldPin.ManifestHash);
        Require(
            manifest.Change == KeyChange.Handover && ChangesFrom(manifest, oldPin.IdentityPublicKey, oldPin.KeyEpoch)
            && !UsesKey(manifest, old.QueueSigningPublicKey),
            PhoneManifestRefusal.BrokenChain);
        return Checked(manifest, signed, old.Groups, ManifestOutcome.NeedsConfirmation);
    }

    internal static bool HasValidCrossSignature(PhoneManifest manifest) =>
        !manifest.ChangesIdentity
        || SigningKeys.Verify(manifest.PreviousIdentityPublicKey, manifest.ToChangeMessage(), manifest.PreviousIdentitySignature);

    private static PhoneManifest VerifySignatures(byte[] signed, Guid userId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(signed);
        var (manifest, body, signature) = PhoneManifestCodec.Parse(signed);
        Require(manifest.UserId == userId, PhoneManifestRefusal.WrongUser);
        Require(manifest.SignedAtMs <= (now + MaxClockLead).ToUnixTimeMilliseconds(), PhoneManifestRefusal.ClockAhead);
        Require(SigningKeys.Verify(manifest.IdentityPublicKey, body, signature), PhoneManifestRefusal.BadSignature);
        Require(HasValidCrossSignature(manifest), PhoneManifestRefusal.BadCrossSignature);
        return manifest;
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

    private static bool UsesKey(PhoneManifest manifest, byte[] key) =>
        manifest.IdentityPublicKey.AsSpan().SequenceEqual(key)
        || manifest.Phones.Any(p => p.UploadPublicKey.AsSpan().SequenceEqual(key));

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

    private static ManifestOutcome OutcomeOf(KeyChange change) => change switch
    {
        KeyChange.None => ManifestOutcome.Accepted,
        KeyChange.Rotation => ManifestOutcome.IdentityRotated,
        _ => ManifestOutcome.NeedsConfirmation,
    };

    private static PhoneManifestCheck Checked(PhoneManifest manifest, byte[] signed, IReadOnlyList<ManifestGroupKey> marks, ManifestOutcome outcome)
    {
        var groups = GroupKeyMarks.Advance(marks, manifest.Groups, manifest.ChangesIdentity);
        var pin = new PhoneManifestPin(
            manifest.UserId,
            manifest.IdentityPublicKey,
            manifest.KeyEpoch,
            manifest.Counter,
            manifest.SignedAtMs,
            SHA256.HashData(signed),
            groups);
        return new PhoneManifestCheck(manifest, pin, outcome);
    }

    private static void Require(bool condition, PhoneManifestRefusal refusal)
    {
        if (!condition)
        {
            throw new PhoneManifestException(refusal);
        }
    }
}
