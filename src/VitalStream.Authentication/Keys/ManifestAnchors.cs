// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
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
public sealed class ManifestAnchors(IOptions<InstanceKeyOptions> options)
{
    private const int MaxPending = 8;

    private readonly Lock gate = new();

    private Dictionary<Guid, AnchorEntry>? entries;

    /// <summary>Records a manifest about to be committed. Call before the commit; a failure stops the commit.</summary>
    public void Propose(Guid userId, byte[] signedManifest)
    {
        var proposed = Describe(signedManifest);
        lock (gate)
        {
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
            Store(userId, Promoted(Copy(Load().GetValueOrDefault(userId)), confirmed));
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

    private static AnchorEntry Copy(AnchorEntry? entry) => new() { Committed = entry?.Committed, Pending = [.. entry?.Pending ?? []] };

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
        return new ManifestAnchor(manifest.Counter, SHA256.HashData(signedManifest), manifest.KeyEpoch, groups);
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
