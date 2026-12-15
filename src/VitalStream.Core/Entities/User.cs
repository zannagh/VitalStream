// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>An account. Its <see cref="Id"/> is the owner id of every other user-scoped row.</summary>
public sealed class User
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public bool IsOwner { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public int KeyEpoch { get; set; }

    /// <summary>Public half of the identity key; null until account setup has created the keys.</summary>
    public byte[]? IdentityPublicKey { get; set; }

    /// <summary>Private half of the identity key, wrapped under the root key. Opaque here.</summary>
    public byte[]? WrappedIdentityKey { get; set; }

    /// <summary>The signed key manifest. Opaque here.</summary>
    public byte[]? Manifest { get; set; }

    public long ManifestCounter { get; set; }

    /// <summary>Version of the health-data consent text the user agreed to at account setup; null before that.</summary>
    public string? ConsentVersion { get; set; }

    /// <summary>When the user gave that consent.</summary>
    public DateTimeOffset? ConsentedAt { get; set; }

    /// <summary>Gets the samples the account stores with a payload; kept by a database trigger, never written here.</summary>
    public long StoredSamples { get; private set; }

    /// <summary>Gets the bytes of those payloads; kept by the same trigger.</summary>
    public long StoredBytes { get; private set; }

    public DateTimeOffset? ResetDueAt { get; set; }

    public DateTimeOffset? DeleteDueAt { get; set; }

    /// <summary>
    /// Whether the owner turned on context data (location points and device events). Off by default; while off, uploads
    /// of the location and device groups are refused.
    /// </summary>
    public bool ContextDataEnabled { get; set; }

    /// <summary>Who makes and holds the account's keys; <see cref="KeyAuthority.Phone"/> for accounts created now, <see cref="KeyAuthority.Server"/> for older ones that have not opted in.</summary>
    public KeyAuthority KeyAuthority { get; set; }

    /// <summary>How far setup has come; <see cref="AccountState.Ready"/> for every account made before phone keys at setup.</summary>
    public AccountState AccountState { get; set; }

    /// <summary>When <see cref="AccountState"/> last changed; an unfinished setup is aged from here, not from creation.</summary>
    public DateTimeOffset AccountStateSince { get; set; }

    /// <summary>
    /// When the account first became <see cref="AccountState.Ready"/>, set once and never cleared; null for an account
    /// whose setup never finished. Only such an account is swept as unfinished, so a reset never deletes one.
    /// </summary>
    public DateTimeOffset? FirstReadyAt { get; set; }

    /// <summary>
    /// The pin of the newest phone-signed manifest (<c>PhoneManifestPinCodec</c>), for accounts whose phone holds the keys;
    /// null before the first one. The next manifest is checked against it. Opaque here.
    /// </summary>
    public byte[]? PhonePin { get; set; }

    /// <summary>
    /// The last server manifest of an account that moved to phone keys, kept 14 days for a backup restore; null otherwise.
    /// Nothing vouches for it any more: the anchor records the move.
    /// </summary>
    public byte[]? SupersededManifest { get; set; }

    /// <summary>When the account moved to phone keys; null while it has not.</summary>
    public DateTimeOffset? SupersededAt { get; set; }
}
