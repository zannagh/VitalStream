// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// How a list of phone-signed manifests, oldest first, splits into the steps every verifier checks (shared vector
/// <c>vs1/manifest-segments.json</c>, the phone's <c>PhoneManifestSlotRules.segments</c>): a time correction ends a segment
/// holding every manifest since the previous correction, as such a run is checked as a whole; every manifest after the
/// last correction is a segment of its own.
/// </summary>
public static class PhoneManifestSegments
{
    /// <summary>The segments of <paramref name="manifests"/>, by <see cref="PhoneManifestCorrections.IsCorrection"/>.</summary>
    public static IReadOnlyList<IReadOnlyList<byte[]>> Split(IReadOnlyList<byte[]> manifests) =>
        Split(manifests, PhoneManifestCorrections.IsCorrection);

    /// <summary>The segments of <paramref name="items"/>, where <paramref name="isCorrection"/> tells a correction apart.</summary>
    /// <typeparam name="T">What stands for a manifest: its bytes, or in tests its change number.</typeparam>
    public static IReadOnlyList<IReadOnlyList<T>> Split<T>(IReadOnlyList<T> items, Func<T, bool> isCorrection)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(isCorrection);
        var parts = new List<IReadOnlyList<T>>();
        var held = new List<T>();
        foreach (var item in items)
        {
            held.Add(item);
            if (isCorrection(item))
            {
                parts.Add(held);
                held = [];
            }
        }

        parts.AddRange(held.Select(item => (IReadOnlyList<T>)[item]));
        return parts;
    }
}
