// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// What the anchor remembers of an account's newest phone-signed manifest: its counter and hash, and the SHA-256 of the pin
/// stored with it, so neither the chain nor the pin can be put back to an older state from the database alone.
/// </summary>
public sealed record PhoneAnchor(long Counter, byte[] Hash, byte[] PinHash)
{
    public override string ToString() => nameof(PhoneAnchor);
}
