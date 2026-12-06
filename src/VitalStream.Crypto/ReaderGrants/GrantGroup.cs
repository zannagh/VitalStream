// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>A group a grant opens, at the group epoch whose key the phone wrapped for the reader.</summary>
public sealed record GrantGroup(string Group, long GroupEpoch)
{
    public override string ToString() => nameof(GrantGroup);
}
