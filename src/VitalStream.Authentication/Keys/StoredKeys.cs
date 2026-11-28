// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>What an unlock reads: the account, its current passphrase wrap with that wrap's KDF parameters, and its group keys.</summary>
internal sealed record StoredKeys(User User, KeyWrap Wrap, KdfParameters Kdf, List<GroupKey> Groups)
{
    public override string ToString() => nameof(StoredKeys);
}
