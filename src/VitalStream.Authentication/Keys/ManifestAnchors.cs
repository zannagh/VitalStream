// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// A high-water mark per account of the manifests this server signed, kept in a file outside Postgres
/// (<see cref="InstanceKeyOptions.AnchorFile"/>), so that someone who can write the database, or restores an older
/// backup of it, cannot make the server vouch for an older manifest. Every manifest is proposed before its transaction
/// commits and confirmed after; the stored manifest is accepted only if it is the confirmed one or one of the proposed
/// ones (which it then becomes), never one below. The file is rewritten whole, through a temporary file and a rename,
/// under one lock (the instance runs as one replica). An account with no entry yet adopts its current manifest once.
/// </summary>
public sealed class ManifestAnchors(IOptions<InstanceKeyOptions> options)
{
    private const int MaxPending = 8;

    private readonly Lock gate = new();

    private Dictionary<Guid, AnchorEntry>? entries;

    /// <summary>Records a manifest about to be committed. Call before the commit; a failure stops the commit.</summary>
    public void Propose(Guid userId, byte[] signedManifest) => Change(userId, entry =>
    {
        entry.Pending.Add(Describe(signedManifest));
        if (entry.Pending.Count > MaxPending)
        {
            entry.Pending.RemoveAt(0);
        }
    });

    /// <summary>Records that a proposed manifest is committed.</summary>
    public void Confirm(Guid userId, byte[] signedManifest) => Change(userId, entry => Promote(entry, Describe(signedManifest)));

    /// <summary>
    /// The anchor of <paramref name="signedManifest"/>, the account's stored manifest, or null when the anchor does not
    /// vouch for it (it is older than the newest committed one, or was never signed here).
    /// </summary>
    public ManifestAnchor? Check(Guid userId, byte[] signedManifest)
    {
        var presented = Describe(signedManifest);
        lock (gate)
        {
            var all = Load();
            if (!all.TryGetValue(userId, out var entry))
            {
                entry = new AnchorEntry { Committed = presented };
                all[userId] = entry;
                Save(all);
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

            Promote(entry, presented);
            Save(all);
            return presented;
        }
    }

    private static void Promote(AnchorEntry entry, ManifestAnchor anchor)
    {
        if (entry.Committed is null || anchor.Counter > entry.Committed.Counter)
        {
            entry.Committed = anchor;
        }

        entry.Pending.RemoveAll(p => p.Counter <= entry.Committed.Counter);
    }

    private static bool Same(ManifestAnchor? a, ManifestAnchor b) =>
        a is not null && a.Counter == b.Counter && a.Hash.AsSpan().SequenceEqual(b.Hash);

    private static ManifestAnchor Describe(byte[] signedManifest)
    {
        var manifest = ManifestSigner.Decode(signedManifest);
        var groups = manifest.Groups.ToDictionary(g => g.Group, g => g.GroupEpoch, StringComparer.Ordinal);
        return new ManifestAnchor(manifest.Counter, SHA256.HashData(signedManifest), manifest.KeyEpoch, groups);
    }

    private void Change(Guid userId, Action<AnchorEntry> change)
    {
        lock (gate)
        {
            var all = Load();
            if (!all.TryGetValue(userId, out var entry))
            {
                entry = new AnchorEntry();
                all[userId] = entry;
            }

            change(entry);
            Save(all);
        }
    }

    private Dictionary<Guid, AnchorEntry> Load()
    {
        if (entries is not null)
        {
            return entries;
        }

        var path = options.Value.AnchorFile;
        entries = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<Guid, AnchorEntry>>(File.ReadAllBytes(path)) ?? []
            : [];
        return entries;
    }

    private void Save(Dictionary<Guid, AnchorEntry> all)
    {
        var path = options.Value.AnchorFile;
        var temporary = path + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, all);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
