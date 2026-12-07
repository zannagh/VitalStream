// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// The account's signed key manifest and the queue-signing key's statement that it is current at
/// <paramref name="IssuedAtMs"/> (unix milliseconds), see <c>SyncFreshness</c>. The phone checks the manifest against its
/// pinned identity key and the statement against its pinned queue-signing key before it uploads anything.
/// </summary>
public sealed record ManifestView(byte[] Manifest, long IssuedAtMs, byte[] FreshnessSignature, bool PhoneMoveAllowed = false);
