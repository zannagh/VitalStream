// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// Checks a run of future-dated manifests that ends with a time correction. Nothing of it is accepted before the closing
/// correction is valid and the owner agreed. "Future" means more than a day after the correction's own time, so a device
/// whose clock is wrong decides the same as every other one.
/// </summary>
public static class PhoneManifestCorrections
{
    /// <summary>How many future-dated manifests one correction may repair.</summary>
    public const int MaxRun = 16;

    private static readonly long LeadMs = (long)PhoneManifestVerifier.MaxClockLead.TotalMilliseconds;

    /// <summary>Checks a run that follows from the pinned manifest, which may itself be future-dated.</summary>
    /// <exception cref="PhoneManifestException">The run is refused.</exception>
    public static PhoneManifestCorrection Verify(IReadOnlyList<byte[]> run, PhoneManifestPin pin, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pin);
        RequireShape(run, 1);
        return Finish(run, 0, pin, now);
    }

    /// <summary>
    /// Checks a run that starts with the handover from server keys. The handover sets the pin's lower bound for corrections.
    /// </summary>
    /// <param name="run">The future-dated manifests and the correction.</param>
    /// <param name="oldSigned">The last manifest in the old format.</param>
    /// <param name="oldPin">Its pin.</param>
    /// <param name="now">The time now.</param>
    /// <exception cref="PhoneManifestException">The run is refused.</exception>
    public static PhoneManifestCorrection VerifyHandover(IReadOnlyList<byte[]> run, byte[] oldSigned, ManifestPin oldPin, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(oldSigned);
        ArgumentNullException.ThrowIfNull(oldPin);
        RequireShape(run, 2);
        var first = PhoneManifestSteps.Handover(run[0], oldSigned, oldPin, null);
        return Finish(run, 1, first.Pin, now);
    }

    /// <summary>
    /// Checks a run that starts with the account's genesis where nothing else can vouch for its identity key (on the server,
    /// once the anchor holds that the account has no manifest): the key is taken on first use, and the first manifest must
    /// be change 1, counter 1, key epoch 1, as <see cref="PhoneManifestVerifier.VerifyGenesis"/> requires.
    /// </summary>
    /// <exception cref="PhoneManifestException">The run is refused.</exception>
    public static PhoneManifestCorrection VerifyGenesis(IReadOnlyList<byte[]> run, Guid userId, DateTimeOffset now)
    {
        RequireShape(run, 2);
        var first = PhoneManifestCodec.Parse(run[0]).Manifest;
        var fingerprint = SigningKeys.Fingerprint(SigningKeys.PhoneIdentityRole, first.IdentityPublicKey);
        var correction = VerifyFirstUse(run, new PhoneManifestFirstUse(userId, fingerprint, 1, 1), now);
        return first is { Change: KeyChange.Genesis, Counter: 1, KeyEpoch: 1 }
            ? correction
            : throw new PhoneManifestException(PhoneManifestRefusal.BrokenChain);
    }

    /// <summary>Whether <paramref name="signed"/> is a well-formed time correction; false for anything else, malformed included.</summary>
    public static bool IsCorrection(byte[] signed)
    {
        try
        {
            return PhoneManifestCodec.Parse(signed).Manifest.Change == KeyChange.TimeCorrection;
        }
        catch (PhoneManifestException)
        {
            return false;
        }
    }

    /// <summary>Checks a run that starts with the first manifest this device sees, which is never a correction.</summary>
    /// <exception cref="PhoneManifestException">The run is refused.</exception>
    public static PhoneManifestCorrection VerifyFirstUse(IReadOnlyList<byte[]> run, PhoneManifestFirstUse firstUse, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(firstUse);
        RequireShape(run, 2);
        var first = PhoneManifestSteps.FirstUse(run[0], firstUse, null);
        return Finish(run, 1, first.Pin, now);
    }

    private static void RequireShape(IReadOnlyList<byte[]> run, int minimum)
    {
        ArgumentNullException.ThrowIfNull(run);
        PhoneManifestSteps.Require(run.Count <= MaxRun + 1, PhoneManifestRefusal.RunTooLong);
        PhoneManifestSteps.Require(run.Count >= minimum, PhoneManifestRefusal.BadCorrection);
        var last = PhoneManifestCodec.Parse(run[^1]).Manifest;
        PhoneManifestSteps.Require(last.Change == KeyChange.TimeCorrection, PhoneManifestRefusal.BadCorrection);
    }

    /// <summary>Takes the run's manifests from <paramref name="start"/> on, then checks the closing correction.</summary>
    private static PhoneManifestCorrection Finish(IReadOnlyList<byte[]> run, int start, PhoneManifestPin pin, DateTimeOffset now)
    {
        for (var i = start; i < run.Count - 1; i++)
        {
            pin = PhoneManifestSteps.Next(run[i], pin, null).Pin;
        }

        var closing = PhoneManifestSteps.Correction(run[^1], pin, now);
        var content = ManifestContent.Of(pin);
        PhoneManifestSteps.Require(content.IsSameAs(ManifestContent.Of(closing)), PhoneManifestRefusal.BadCorrection);
        var (good, future) = Split(pin, run.Count - 1, closing);
        var end = PhoneManifestSteps.Accept(closing, run[^1], KeyHistory.Of(pin), good, content, pin.NotBeforeMs);
        return new PhoneManifestCorrection(
            good.Count == 0 ? null : good[^1].SignedAtMs,
            [.. future, content.StepTo(closing)],
            new PendingPhoneManifestPin(end.Pin));
    }

    /// <summary>
    /// Splits the known steps into good and future-dated ones. Every new manifest must be future-dated, and at most
    /// <see cref="MaxRun"/> may be. Only manifests after the last good one and the last correction may be re-dated, and the
    /// correction is not dated before either.
    /// </summary>
    private static (List<ManifestStep> Good, List<ManifestStep> Future) Split(PhoneManifestPin pin, int added, PhoneManifest closing)
    {
        var good = pin.Recent.Where(s => !IsFuture(s, closing)).ToList();
        var future = pin.Recent.Where(s => IsFuture(s, closing)).ToList();
        PhoneManifestSteps.Require(future.Count <= MaxRun, PhoneManifestRefusal.RunTooLong);
        var notBefore = Math.Max(good.Count == 0 ? long.MinValue : good[^1].SignedAtMs, pin.NotBeforeMs ?? long.MinValue);
        PhoneManifestSteps.Require(
            future.Count >= Math.Max(1, added)
            && pin.Recent.Skip(good.Count).All(s => IsFuture(s, closing) && s.Change != KeyChange.TimeCorrection)
            && closing.SignedAtMs >= notBefore,
            PhoneManifestRefusal.BadCorrection);
        return (good, future);
    }

    /// <summary>Both times are at least 1, so the subtraction cannot overflow.</summary>
    private static bool IsFuture(ManifestStep step, PhoneManifest closing) => step.SignedAtMs - closing.SignedAtMs > LeadMs;
}
