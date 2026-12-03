// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>The newest key seen for each group. Group keys only move forward: a higher epoch always means a new key.</summary>
internal static class GroupKeyMarks
{
    /// <summary>Checks <paramref name="listed"/> against <paramref name="marks"/> and returns the new marks, by name.</summary>
    /// <exception cref="PhoneManifestException">A group goes back, changes in place, or is kept where it must be new.</exception>
    public static List<ManifestGroupKey> Advance(IReadOnlyList<ManifestGroupKey> marks, IReadOnlyList<ManifestGroupKey> listed, bool mustBeNew)
    {
        var next = marks.ToDictionary(m => m.Group, StringComparer.Ordinal);
        foreach (var group in listed)
        {
            if (next.TryGetValue(group.Group, out var mark) && !Follows(mark, group, mustBeNew))
            {
                throw new PhoneManifestException(PhoneManifestRefusal.GroupRollback);
            }

            next[group.Group] = group;
        }

        return [.. next.Values.OrderBy(m => m.Group, StringComparer.Ordinal)];
    }

    private static bool Follows(ManifestGroupKey mark, ManifestGroupKey listed, bool mustBeNew)
    {
        var sameKey = mark.PublicKey.AsSpan().SequenceEqual(listed.PublicKey);
        return listed.GroupEpoch == mark.GroupEpoch
            ? sameKey && !mustBeNew
            : listed.GroupEpoch > mark.GroupEpoch && !sameKey;
    }
}
