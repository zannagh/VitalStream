// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>The newest key seen for a group and the key epoch it was last listed in.</summary>
public sealed record GroupKeyMark(string Group, long GroupEpoch, byte[] PublicKey, long KeyEpoch)
{
    public override string ToString() => nameof(GroupKeyMark);
}
