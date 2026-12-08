// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// Checks a phone-signed manifest. Each one must follow directly from the pinned one: next counter, hash of the one
/// before, same identity key or a change the old key signed. The old format is never accepted here, and neither is a time
/// correction, which <see cref="PhoneManifestCorrections"/> checks.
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
        var verified = PhoneManifestSteps.FirstUse(signed, firstUse, now);
        return new PhoneManifestCheck(verified.Manifest, verified.Pin, ManifestOutcome.Accepted);
    }

    /// <summary>
    /// Checks an account's first manifest where nothing else can vouch for its identity key: on the server, once the anchor
    /// holds that the account has no manifest. The key is taken on first use; only a genesis (change 1, counter 1, key
    /// epoch 1) is accepted, so a later manifest cannot start a chain somewhere in the middle.
    /// </summary>
    /// <exception cref="PhoneManifestException">The manifest is refused.</exception>
    public static PhoneManifestCheck VerifyGenesis(byte[] signed, Guid userId, DateTimeOffset now)
    {
        var parsed = PhoneManifestCodec.Parse(signed).Manifest;
        var fingerprint = SigningKeys.Fingerprint(SigningKeys.PhoneIdentityRole, parsed.IdentityPublicKey);
        var check = VerifyFirstUse(signed, new PhoneManifestFirstUse(userId, fingerprint, 1, 1), now);
        var manifest = check.Manifest;
        return manifest is { Change: KeyChange.Genesis, Counter: 1, KeyEpoch: 1 }
            ? check
            : throw new PhoneManifestException(PhoneManifestRefusal.BrokenChain);
    }

    /// <summary>Checks a manifest against the pin of the last accepted one.</summary>
    /// <exception cref="PhoneManifestException">The manifest is refused.</exception>
    public static PhoneManifestCheck Verify(byte[] signed, PhoneManifestPin pin, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var manifest = PhoneManifestSteps.VerifySignatures(signed, pin.UserId, now);
        if (SHA256.HashData(signed).AsSpan().SequenceEqual(pin.ManifestHash))
        {
            return new PhoneManifestCheck(manifest, pin, ManifestOutcome.Accepted);
        }

        var verified = PhoneManifestSteps.Next(signed, pin, now);
        return new PhoneManifestCheck(verified.Manifest, verified.Pin, OutcomeOf(signed, pin));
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
        var verified = PhoneManifestSteps.Handover(signed, oldSigned, oldPin, now);
        return new PhoneManifestCheck(verified.Manifest, verified.Pin, ManifestOutcome.NeedsConfirmation);
    }

    /// <summary>
    /// What the pinned phone's upload key signs to agree to a routine rotation:
    /// <c>canon("VS1", "key-cosign", 2, SHA-256(body))</c>. The body names the account.
    /// </summary>
    public static byte[] CoSignMessage(ReadOnlySpan<byte> body) => new CanonicalWriter()
        .Add(Vs1Suite.Name)
        .Add(Vs1Suite.KeyCoSignLabel)
        .Add(PhoneManifest.Version)
        .Add(SHA256.HashData(body))
        .ToArray();

    /// <summary>
    /// The manifest in <paramref name="signed"/> and whether it carries a co-signature, read without checking anything:
    /// only to route a request before the shared checks run on it. Throws <see cref="PhoneManifestException"/> when it
    /// does not parse.
    /// </summary>
    public static (PhoneManifest Manifest, bool CoSigned) ReadUnchecked(byte[] signed)
    {
        var (manifest, _, _, coSignature) = PhoneManifestCodec.Parse(signed);
        return (manifest, coSignature.Length > 0);
    }

    // A routine rotation is only told to the owner when the pinned phone's upload key co-signed it (the current phone
    // agrees) and it keeps that phone. Without the co-signature, someone holding the identity key could move the account
    // to keys of their own, also under the pinned phone's id; a move to another phone could rest on a stolen phone's
    // agreement. Both need the owner's confirmation, as a change for cause does. A co-signature that does not verify is
    // refused.
    private static ManifestOutcome OutcomeOf(byte[] signed, PhoneManifestPin pin)
    {
        var (manifest, body, _, coSignature) = PhoneManifestCodec.Parse(signed);
        if (manifest.Change != KeyChange.Rotation)
        {
            return manifest.Change == KeyChange.None ? ManifestOutcome.Accepted : ManifestOutcome.NeedsConfirmation;
        }

        if (coSignature.Length == 0)
        {
            return ManifestOutcome.NeedsConfirmation;
        }

        PhoneManifestSteps.Require(
            SigningKeys.Verify(pin.Phone.UploadPublicKey, CoSignMessage(body), coSignature),
            PhoneManifestRefusal.BadCoSignature);
        return manifest.Phones.All(p => p.PhoneId == pin.Phone.PhoneId) ? ManifestOutcome.IdentityRotated : ManifestOutcome.NeedsConfirmation;
    }
}
