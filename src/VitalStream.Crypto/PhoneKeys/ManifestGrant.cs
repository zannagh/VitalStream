// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>A grant in force: its id and the SHA-256 of the signed grant. The grant itself is defined with approvals.</summary>
public sealed record ManifestGrant(Guid GrantId, byte[] Hash)
{
    public override string ToString() => nameof(ManifestGrant);
}
