// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// What the anchor remembers of one signed manifest: its counter and hash, and the key and group epochs it lists, so
/// uploads can be checked against them without trusting the database.
/// </summary>
public sealed record ManifestAnchor(long Counter, byte[] Hash, long KeyEpoch, Dictionary<string, long> GroupEpochs)
{
    public override string ToString() => nameof(ManifestAnchor);
}
