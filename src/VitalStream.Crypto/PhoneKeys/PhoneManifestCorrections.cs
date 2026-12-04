// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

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

    /// <summary>Checks a run that follows from the pinned manifest, which may itself be future-dated.</summary>
    /// <exception cref="PhoneManifestException">The run is refused.</exception>
    public static PhoneManifestCorrection Verify(IReadOnlyList<byte[]> run, PhoneManifestPin pin, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pin);
        RequireShape(run, 1);
        return Finish(run, 0, pin, pin.Recent, ManifestContent.Of(pin), [], now);
    }

    /// <summary>Checks a run that starts with the handover from server keys.</summary>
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
        var step = ManifestContent.Of(SignedManifest.Parse(oldSigned).Manifest).StepTo(first.Manifest);
        return Finish(run, 1, first.Pin, [], ManifestContent.Of(first.Pin), [step], now);
    }

    /// <summary>Checks a run that starts with the first manifest this device sees.</summary>
    /// <exception cref="PhoneManifestException">The run is refused.</exception>
    public static PhoneManifestCorrection VerifyFirstUse(IReadOnlyList<byte[]> run, PhoneManifestFirstUse firstUse, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(firstUse);
        RequireShape(run, 2);
        var first = PhoneManifestSteps.FirstUse(run[0], firstUse, null);
        PhoneManifestSteps.Require(first.Manifest.Change != KeyChange.TimeCorrection, PhoneManifestRefusal.BadCorrection);
        return Finish(run, 1, first.Pin, [], ManifestContent.Of(first.Pin), [ManifestContent.Nothing.StepTo(first.Manifest)], now);
    }

    private static void RequireShape(IReadOnlyList<byte[]> run, int minimum)
    {
        ArgumentNullException.ThrowIfNull(run);
        PhoneManifestSteps.Require(run.Count <= MaxRun + 1, PhoneManifestRefusal.RunTooLong);
        PhoneManifestSteps.Require(run.Count >= minimum, PhoneManifestRefusal.BadCorrection);
        var last = PhoneManifestCodec.Parse(run[^1]).Manifest;
        PhoneManifestSteps.Require(last.Change == KeyChange.TimeCorrection, PhoneManifestRefusal.BadCorrection);
    }

    private static PhoneManifestCorrection Finish(
        IReadOnlyList<byte[]> run,
        int start,
        PhoneManifestPin pin,
        IReadOnlyList<ManifestTime> known,
        ManifestContent content,
        List<CorrectionStep> steps,
        DateTimeOffset now)
    {
        for (var i = start; i < run.Count - 1; i++)
        {
            var next = PhoneManifestSteps.Next(run[i], pin, null);
            steps.Add(content.StepTo(next.Manifest));
            content = ManifestContent.Of(next.Manifest);
            pin = next.Pin;
        }

        var closing = PhoneManifestSteps.Correction(run[^1], pin, now);
        PhoneManifestSteps.Require(content.IsSameAs(ManifestContent.Of(closing)), PhoneManifestRefusal.BadCorrection);
        var good = RequireFuture(pin, run.Count - 1, closing);
        steps.Add(content.StepTo(closing));
        var end = PhoneManifestSteps.Accept(closing, run[^1], KeyHistory.Of(pin), good);
        return new PhoneManifestCorrection(
            good.Count == 0 ? null : good[^1].SignedAtMs,
            [.. known.Where(t => IsFuture(t, closing)).Select(t => t.SignedAtMs)],
            steps,
            new PendingPhoneManifestPin(end.Pin));
    }

    /// <summary>The last manifests must be future-dated, all new ones among them, and the one before not after the correction.</summary>
    private static List<ManifestTime> RequireFuture(PhoneManifestPin pin, int added, PhoneManifest closing)
    {
        var good = pin.Recent.Where(t => !IsFuture(t, closing)).ToList();
        var future = pin.Recent.Count - good.Count;
        PhoneManifestSteps.Require(future <= MaxRun, PhoneManifestRefusal.RunTooLong);
        PhoneManifestSteps.Require(
            future >= Math.Max(1, added) && (good.Count == 0 || closing.SignedAtMs >= good[^1].SignedAtMs),
            PhoneManifestRefusal.BadCorrection);
        return good;
    }

    /// <summary>Both times are at least 1, so the subtraction cannot overflow.</summary>
    private static bool IsFuture(ManifestTime time, PhoneManifest closing) =>
        time.SignedAtMs - closing.SignedAtMs > (long)PhoneManifestVerifier.MaxClockLead.TotalMilliseconds;
}
