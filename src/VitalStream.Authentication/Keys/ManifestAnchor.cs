// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// What the anchor remembers of one signed manifest: its counter and hash, the key and group epochs it lists, and the
/// identity key that signed it, so uploads, unlocks and the next manifest can be checked without trusting the database.
/// <paramref name="IdentityKey"/> is null only in entries written before it was recorded, until it is filled in from a
/// stored manifest whose hash matches.
/// </summary>
public sealed record ManifestAnchor(long Counter, byte[] Hash, long KeyEpoch, Dictionary<string, long> GroupEpochs, byte[]? IdentityKey = null)
{
    public override string ToString() => nameof(ManifestAnchor);
}
