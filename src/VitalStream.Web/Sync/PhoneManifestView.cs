// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// The answer of <c>GET /sync/v1/phone-manifest</c>. With a <paramref name="Manifest"/>, the account's newest phone-signed
/// manifest, and <paramref name="Signature"/> is the queue-signing key's freshness statement for it at
/// <paramref name="IssuedAtMs"/> (unix milliseconds), see <c>SyncFreshness</c>. With none, the server holds no manifest for
/// the account, and <paramref name="Signature"/> is the queue-signing key's statement of that (<c>NoManifestStatement</c>);
/// only that statement, verified, lets a phone start a new account's keys. <paramref name="QueueSigningKey"/> is the
/// queue-signing key's public key, for a phone that pinned only its fingerprint at pairing and checks it against that.
/// </summary>
public sealed record PhoneManifestView(byte[]? Manifest, long IssuedAtMs, byte[] Signature, byte[] QueueSigningKey);
