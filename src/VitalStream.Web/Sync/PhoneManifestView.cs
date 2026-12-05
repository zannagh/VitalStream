// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// The answer of <c>GET /sync/v1/phone-manifest</c>. <paramref name="Manifest"/> is null when the server holds no manifest
/// for the account; <paramref name="Signature"/> is then the queue-signing key's statement of that at
/// <paramref name="IssuedAtMs"/> (unix milliseconds), see <c>NoManifestStatement</c>. Only that statement, verified, lets a
/// phone start a new account's keys.
/// </summary>
public sealed record PhoneManifestView(byte[]? Manifest, long IssuedAtMs, byte[] Signature);
