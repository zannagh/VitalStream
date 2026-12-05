// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// One phone-signed manifest the server accepted for an account whose phone holds the keys (docs/phone-keys.md). Kept so
/// a phone that lost its copy, or another device behind, can be given the same bytes again. Opaque here. Only the newest
/// row is vouched for, by the anchor; an older row must be checked against the chain (the hash links from it up to the
/// anchored newest one) before it is ever served, since a database writer can change it. Nothing serves older rows yet.
/// </summary>
public sealed class PhoneManifestRow
{
    public Guid UserId { get; set; }

    public long Counter { get; set; }

    /// <summary>Gets or sets the signed manifest, exactly as the phone sent it.</summary>
    public required byte[] Signed { get; set; }

    /// <summary>Gets or sets the SHA-256 of <see cref="Signed"/>.</summary>
    public required byte[] Hash { get; set; }

    /// <summary>Gets or sets when the server accepted it; the per-account daily limit counts these.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}
