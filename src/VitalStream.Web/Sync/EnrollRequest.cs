// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>A phone's enrollment.</summary>
/// <param name="Code">The pairing code from the QR code or from a passphrase unlock on the phone.</param>
/// <param name="Model">The phone's model identifier, printable ASCII, at most 64 characters.</param>
/// <param name="OsVersion">Its OS version, the same way.</param>
/// <param name="PublicKey">The phone's X25519 device key, 32 bytes, base64.</param>
/// <param name="SecretHash">SHA-256 of the phone's first 32-byte secret, base64.</param>
public sealed record EnrollRequest(string? Code, string? Model, string? OsVersion, byte[]? PublicKey, byte[]? SecretHash)
{
    public override string ToString() => nameof(EnrollRequest);
}
