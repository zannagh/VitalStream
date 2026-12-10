// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>A new setup code, shown once in the setup QR.</summary>
public sealed record IssuedSetupCode(byte[] Code, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(IssuedSetupCode);
}
