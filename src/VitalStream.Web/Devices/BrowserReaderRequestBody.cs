// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>
/// A browser's approval request, in base64: its X25519 public key, the SHA-256 of the QR's secret, and the 32-byte secret
/// its sealed reads will be signed with (never shown anywhere, and kept by the server only as a sealed derived key).
/// </summary>
public sealed record BrowserReaderRequestBody(byte[]? PublicKey, byte[]? SecretHash, byte[]? AuthSecret);
