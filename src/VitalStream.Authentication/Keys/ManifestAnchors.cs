// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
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
/// (<see cref="AnchorFile"/>) and only then replaces the one in memory, so memory never runs ahead of the file; all of it
/// under one lock (the instance runs as one replica). An account with no entry yet adopts its current manifest once.
/// </summary>
public sealed class ManifestAnchors(IOptions<InstanceKeyOptions> options, TimeProvider time)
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
            if (!AnchorRules.MayAnchor(Load().GetValueOrDefault(userId), userId, signedManifest, time.GetUtcNow()))
            {
                throw new InvalidOperationException("The manifest does not follow the anchored one.");
            }

            var entry = Copy(Load().GetValueOrDefault(userId));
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
            var entry = Copy(Load().GetValueOrDefault(userId));
            var before = entry.Committed;
            entry = Promoted(entry, confirmed);
            if (AnchorRules.ChangesIdentity(before, entry.Committed!))
            {
                // The reset's new keys (or a cross-signed rotation) are in place: no further unsigned key change.
                entry.NewIdentityAllowed = false;
                entry.ResetRequestedAt = null;
            }

            Store(userId, entry);
        }
    }

    /// <summary>
    /// Whether the account's stored identity key and key epoch are those of its stored manifest, and the anchor vouches
    /// for that manifest. Keys are opened, and pairing codes handed out, only then: an identity key, group keys or wraps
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

    /// <summary>Records that a reset was requested at <paramref name="at"/> (the earliest request counts). Call before it commits.</summary>
    public void RequestReset(Guid userId, DateTimeOffset at)
    {
        lock (gate)
        {
            var entry = Copy(Load().GetValueOrDefault(userId));
            if (entry.ResetRequestedAt is null)
            {
                entry.ResetRequestedAt = at;
                Store(userId, entry);
            }
        }
    }

    /// <summary>Forgets a requested reset (cancelled, or made moot by a rotation or recovery). Call before that commits.</summary>
    public void CancelReset(Guid userId)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is { ResetRequestedAt: not null } current)
            {
                var entry = Copy(current);
                entry.ResetRequestedAt = null;
                Store(userId, entry);
            }
        }
    }

    /// <summary>
    /// Whether a reset may be carried out now: one was requested through this server at least <paramref name="delay"/>
    /// ago (a due time set in the database alone does not count), or the account has nothing anchored. On true, the
    /// account may anchor a new identity key without a cross-signature once. Call inside the reset's transaction.
    /// </summary>
    public bool TryCarryOutReset(Guid userId, DateTimeOffset now, TimeSpan delay)
    {
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            if (current is null || (current.Committed is null && current.Pending.Count == 0))
            {
                return true;
            }

            if (current.ResetRequestedAt is not { } requested || requested + delay > now)
            {
                return false;
            }

            var entry = Copy(current);
            entry.ResetRequestedAt = null;
            entry.NewIdentityAllowed = true;
            Store(userId, entry);
            return true;
        }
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
            if (!Load().TryGetValue(userId, out var entry))
            {
                Store(userId, new AnchorEntry { Committed = presented });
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

    /// <summary>Whether the anchor file exists at all; without it every account adopts its stored manifest once.</summary>
    public bool FileExists() => File.Exists(options.Value.AnchorFile);

    private static AnchorEntry Copy(AnchorEntry? entry) => new()
    {
        Committed = entry?.Committed,
        Pending = [.. entry?.Pending ?? []],
        ResetRequestedAt = entry?.ResetRequestedAt,
        NewIdentityAllowed = entry?.NewIdentityAllowed ?? false,
    };

    private static AnchorEntry Promoted(AnchorEntry entry, ManifestAnchor anchor)
    {
        if (entry.Committed is null || anchor.Counter > entry.Committed.Counter)
        {
            entry.Committed = anchor;
        }

        entry.Pending.RemoveAll(p => p.Counter <= entry.Committed.Counter);
        return entry;
    }

    private static bool Same(ManifestAnchor? a, ManifestAnchor b) =>
        a is not null && a.Counter == b.Counter && a.Hash.AsSpan().SequenceEqual(b.Hash);

    private static ManifestAnchor Describe(byte[] signedManifest)
    {
        var manifest = ManifestSigner.Decode(signedManifest);
        var groups = manifest.Groups.ToDictionary(g => g.Group, g => g.GroupEpoch, StringComparer.Ordinal);
        return new ManifestAnchor(manifest.Counter, SHA256.HashData(signedManifest), manifest.KeyEpoch, groups, manifest.IdentityPublicKey);
    }

    private Dictionary<Guid, AnchorEntry> Load() => entries ??= AnchorFile.Read(options.Value.AnchorFile);

    // Called under the lock with a fresh entry; a failed write leaves memory as it was.
    private void Store(Guid userId, AnchorEntry entry)
    {
        var next = new Dictionary<Guid, AnchorEntry>(Load()) { [userId] = entry };
        AnchorFile.Write(options.Value.AnchorFile, next);
        entries = next;
    }
}
