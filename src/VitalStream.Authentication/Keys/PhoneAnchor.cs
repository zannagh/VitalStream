// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// What the anchor remembers of an account's newest phone-signed manifest: its counter and hash, and the SHA-256 of the pin
/// stored with it, so neither the chain nor the pin can be put back to an older state from the database alone. Beside them the
/// phone that pin names, so a takeover is finished without the database; null in an entry of an earlier server, until the
/// head is next read.
/// </summary>
public sealed record PhoneAnchor(long Counter, byte[] Hash, byte[] PinHash, Guid? PhoneId = null)
{
    public override string ToString() => nameof(PhoneAnchor);
}
