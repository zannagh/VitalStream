// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

/// <summary>What a phone sends to enroll: the setup or recovery code from the QR, what it is, its X25519 key and the hash of its first secret.</summary>
public sealed record Enrollment(string Code, string Model, string OsVersion, byte[] PublicKey, byte[] SecretHash)
{
    public override string ToString() => nameof(Enrollment);
}
