// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// A verified time correction. The owner must see all of it and agree before <see cref="PendingPin"/> is released.
/// </summary>
/// <param name="LastGoodAtMs">Time of the last manifest before the future ones; null when this device never saw it.</param>
/// <param name="PinnedFutureMs">Times of future manifests this device had already accepted.</param>
/// <param name="Steps">Every manifest of the run, the correction last.</param>
/// <param name="PendingPin">The pin to store once the owner agreed.</param>
public sealed record PhoneManifestCorrection(
    long? LastGoodAtMs,
    IReadOnlyList<long> PinnedFutureMs,
    IReadOnlyList<CorrectionStep> Steps,
    PendingPhoneManifestPin PendingPin)
{
    public override string ToString() => nameof(PhoneManifestCorrection);
}
