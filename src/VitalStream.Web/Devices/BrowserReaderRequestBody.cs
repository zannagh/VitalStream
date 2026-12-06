// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>A browser's approval request: its X25519 public key and the SHA-256 of the QR's secret, both in base64.</summary>
public sealed record BrowserReaderRequestBody(byte[]? PublicKey, byte[]? SecretHash);
