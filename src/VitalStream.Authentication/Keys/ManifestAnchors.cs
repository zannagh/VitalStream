// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// A high-water mark per account of the manifests this server signed, kept in a file outside Postgres
/// (<see cref="InstanceKeyOptions.AnchorFile"/>), so that someone who can write the database, or restores an older
/// backup of it, cannot make the server vouch for an older manifest. Every manifest is proposed before its transaction
/// commits and confirmed after; the stored manifest is accepted only if it is the confirmed one or one of the proposed
/// ones (which it then becomes), never one below. Every change builds a new table, writes it durably
/// (<see cref="DurableJsonFile"/>) and only then replaces the one in memory, so memory never runs ahead of the file; all of it
/// under one lock (the instance runs as one replica). An account with no entry yet adopts its current manifest once.
/// </summary>
public sealed partial class ManifestAnchors(IOptions<InstanceKeyOptions> options, TimeProvider time)
{
    private const int MaxPending = 8;

    private readonly Lock gate = new();

    private Dictionary<Guid, AnchorEntry>? entries;

    /// <summary>
    /// Records a manifest about to be committed. Call before the commit; a failure stops the commit. A manifest that does
    /// not follow the anchored ones (see <see cref="AnchorRules"/>) is refused with <see cref="InvalidOperationException"/>,
    /// so a key change nobody authorised (an identity key planted in the database) never becomes anchored.
    /// </summary>
    public void Propose(Guid userId, byte[] signedManifest)
    {
        var proposed = Describe(signedManifest);
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            var now = time.GetUtcNow();

            // A move's change 2 blocks server-format manifests while the move lasts; after it, the move is stale (its commit
            // never showed: the database still holds server keys) and goes.
            var moving = current is { MovedAtCounter: not null }
                || (current?.PhoneMove is { Proposed: not null } m && now <= m.Until);
            if (Tombstoned(userId) || moving || OptedIn(current) || !AnchorRules.MayAnchor(current, userId, signedManifest, now))
            {
                throw new InvalidOperationException("The manifest does not follow the anchored one.");
            }

            // Any manifest proposed after a reset ends the reset's "no manifest" (see HoldsNoManifest).
            var entry = Copy(current);
            entry.KeysGoneAtCounter = null;
            if (entry.PhoneMove is { } stale)
            {
                entry.PhonePending.RemoveAll(p => stale.Proposed is { } q && SamePhone(p, q));
                entry.PhoneMove = null;
            }

            entry.Pending.Add(proposed);
            if (entry.Pending.Count > MaxPending)
            {
                entry.Pending.RemoveAt(0);
            }

            Store(userId, entry);
        }
    }

    /// <summary>Records that a proposed manifest is committed.</summary>
    public void Confirm(Guid userId, byte[] signedManifest)
    {
        var confirmed = Describe(signedManifest);
        lock (gate)
        {
            Store(userId, Promoted(Copy(Load().GetValueOrDefault(userId)), confirmed));
        }
    }

    /// <summary>
    /// Whether the account's stored identity key and key epoch are those of its stored manifest, and the anchor vouches
    /// for that manifest. Server-held keys are opened only then: an identity key, group keys or wraps
    /// someone planted in the database do not match the anchored manifest.
    /// </summary>
    public bool VouchesFor(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Manifest is null || user.IdentityPublicKey is null || Check(user.Id, user.Manifest) is null)
        {
            return false;
        }

        var manifest = ManifestSigner.Decode(user.Manifest);
        return manifest.UserId == user.Id && manifest.KeyEpoch == user.KeyEpoch
            && CryptographicOperations.FixedTimeEquals(manifest.IdentityPublicKey, user.IdentityPublicKey);
    }

    /// <summary>The accounts whose anchored manifest does not record its identity key yet.</summary>
    public IReadOnlyList<Guid> WithoutIdentityKey()
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.Committed is { IdentityKey: null }).Select(e => e.Key)];
        }
    }

    /// <summary>
    /// The anchor of <paramref name="signedManifest"/>, the account's stored manifest, or null when the anchor does not
    /// vouch for it (it is older than the newest committed one, or was never signed here).
    /// </summary>
    public ManifestAnchor? Check(Guid userId, byte[] signedManifest)
    {
        var presented = Describe(signedManifest);
        lock (gate)
        {
            // A deleted account (its rows put back from an older backup, say) is never vouched for again, and neither is
            // a server manifest of an account that moved to phone keys or opted in to them.
            var held = Load().GetValueOrDefault(userId);
            if (Tombstoned(userId) || held is { MovedAtCounter: not null } || OptedIn(held))
            {
                return null;
            }

            // A reset recorded here means the anchor knew the account; a manifest found in its row since was never proposed.
            if (held is { Committed: null, Pending.Count: 0, KeysGoneAtCounter: not null })
            {
                return null;
            }

            if (!Load().TryGetValue(userId, out var entry) || entry is { Committed: null, Pending.Count: 0 })
            {
                // Nothing anchored yet (an entry may hold only a deletion request): the stored manifest is adopted once.
                var adopted = Copy(entry);
                adopted.Committed = presented;
                Store(userId, adopted);
                return presented;
            }

            if (Same(entry.Committed, presented))
            {
                if (entry.Committed!.IdentityKey is null)
                {
                    // Written before identity keys were recorded; the hash matches, so this manifest is the anchored one.
                    var filled = Copy(entry);
                    filled.Committed = presented;
                    Store(userId, filled);
                    return presented;
                }

                return entry.Committed;
            }

            if (!entry.Pending.Any(p => Same(p, presented)))
            {
                return null;
            }

            Store(userId, Promoted(Copy(entry), presented));
            return presented;
        }
    }

    /// <summary>Whether the anchor file exists and holds what this server writes; a file that does not is marked lost.</summary>
    public bool IsUsable()
    {
        lock (gate)
        {
            try
            {
                return Load().Count > 0;
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException)
            {
                return false;
            }
        }
    }

    /// <summary>Whether the anchor file exists at all; without it every account adopts its stored manifest once.</summary>
    public bool FileExists() => File.Exists(options.Value.AnchorFile);

    private static AnchorEntry Copy(AnchorEntry? entry) => new()
    {
        Committed = entry?.Committed,
        Pending = [.. entry?.Pending ?? []],
        ResetRequestedAt = entry?.ResetRequestedAt,
        ResetRequestIntent = entry?.ResetRequestIntent,
        ResetCarryingOut = entry?.ResetCarryingOut,
        Allowance = entry?.Allowance,
        KeysGoneAtCounter = entry?.KeysGoneAtCounter,
        PhoneOptInAt = entry?.PhoneOptInAt,
        PhoneCommitted = entry?.PhoneCommitted,
        PhonePending = [.. entry?.PhonePending ?? []],
        PhoneMove = entry?.PhoneMove,
        PhoneFrozenUntil = entry?.PhoneFrozenUntil,
        PhoneRecovery = entry?.PhoneRecovery,
        RecoveryBlockedUntil = entry?.RecoveryBlockedUntil,
        RecoveryWebCancelUsed = entry?.RecoveryWebCancelUsed ?? false,
        KitRenewal = entry?.KitRenewal,
        PhoneUnpair = entry?.PhoneUnpair,
        MovedAtCounter = entry?.MovedAtCounter,
        MovedAt = entry?.MovedAt,
        DeleteRequestedAt = entry?.DeleteRequestedAt,
        DeleteRequestIntent = entry?.DeleteRequestIntent,
        DeleteCarryingOut = entry?.DeleteCarryingOut,
        GrantsWithdrawnAt = entry?.GrantsWithdrawnAt,
        RevokedCredentials = new Dictionary<Guid, DateTimeOffset>(entry?.RevokedCredentials ?? []),
        RemovedPasskeys = new Dictionary<Guid, DateTimeOffset>(entry?.RemovedPasskeys ?? []),
        PausedWebhooks = [.. entry?.PausedWebhooks ?? []],
        LeakedManagementKeys = [.. entry?.LeakedManagementKeys ?? []],
        DeletedWebhooks = [.. entry?.DeletedWebhooks ?? []],
    };

    // Whichever path makes a manifest the committed one (Confirm, or Check finding it stored), a new identity key
    // consumes the allowance in the same write, so it can never anchor a second unsigned key.
    private static AnchorEntry Promoted(AnchorEntry entry, ManifestAnchor anchor)
    {
        var before = entry.Committed;
        if (entry.Committed is null || anchor.Counter > entry.Committed.Counter)
        {
            entry.Committed = anchor;
        }

        entry.Pending.RemoveAll(p => p.Counter <= entry.Committed.Counter);
        if (!ReferenceEquals(before, entry.Committed) && AnchorRules.ChangesIdentity(before, entry.Committed))
        {
            entry.Allowance = null;
        }

        return entry;
    }

    // An account that opted in to phone keys never takes a server manifest: not proposed, and not adopted from the
    // database either, so a database writer cannot plant server keys for it. Only a reset carried out clears it, and only once it was used.
    private static bool OptedIn(AnchorEntry? entry) => entry?.PhoneOptInAt is not null;

    private static bool Same(ManifestAnchor? a, ManifestAnchor b) =>
        a is not null && a.Counter == b.Counter && a.Hash.AsSpan().SequenceEqual(b.Hash);

    private static ManifestAnchor Describe(byte[] signedManifest)
    {
        var manifest = ManifestSigner.Decode(signedManifest);
        var groups = manifest.Groups.ToDictionary(g => g.Group, g => g.GroupEpoch, StringComparer.Ordinal);
        return new ManifestAnchor(manifest.Counter, SHA256.HashData(signedManifest), manifest.KeyEpoch, groups, manifest.IdentityPublicKey);
    }

    // An existing file that cannot be what was written is a lost one, never a fresh one. It was never written empty.
    private Dictionary<Guid, AnchorEntry> Load()
    {
        if (entries is not null)
        {
            return entries;
        }

        try
        {
            var read = DurableJsonFile.Read<AnchorEntry>(options.Value.AnchorFile);
            return entries = read.Count > 0 || !FileExists() ? read : throw new InvalidDataException("The anchor file holds no entries.");
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            MarkLost();
            throw;
        }
    }

    // Called under the lock with a fresh entry; a failed write leaves memory as it was.
    private void Store(Guid userId, AnchorEntry entry)
    {
        var next = new Dictionary<Guid, AnchorEntry>(Load()) { [userId] = entry };
        DurableJsonFile.Write(options.Value.AnchorFile, next);
        entries = next;
    }
}
