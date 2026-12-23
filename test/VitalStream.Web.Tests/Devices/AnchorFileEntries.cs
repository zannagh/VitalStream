// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Writes anchor entries straight into the anchor file, as a server from before the removal left them: a committed server
/// manifest (which no server writes any more), or a move from it to phone keys. A host reads them as after a restart.
/// </summary>
internal static class AnchorFileEntries
{
    /// <summary>A server manifest as an earlier server anchored it, under an identity key of its own.</summary>
    public static ManifestAnchor ServerManifest(long counter, long keyEpoch = 1) =>
        new(counter, SHA256.HashData(BitConverter.GetBytes(counter)), keyEpoch, new Dictionary<string, long> { ["activity"] = 1 }, RandomNumberGenerator.GetBytes(32));

    /// <summary>Changes the account's entry in the file (a new one when it has none).</summary>
    public static void Record(string path, Guid userId, Action<AnchorEntry> change)
    {
        var entries = DurableJsonFile.Read<AnchorEntry>(path);
        if (!entries.TryGetValue(userId, out var entry))
        {
            entry = new AnchorEntry();
            entries[userId] = entry;
        }

        change(entry);
        DurableJsonFile.Write(path, entries);
    }

    /// <summary>The account's server manifest 1 committed, with no reset since.</summary>
    public static void ServerAnchored(string path, Guid userId) => Record(path, userId, entry => entry.Committed = ServerManifest(1));

    /// <summary>The account moved from server manifest 1 to the phone chain whose committed head is <paramref name="head"/>.</summary>
    public static void Moved(string path, Guid userId, PhoneAnchor head, DateTimeOffset at) => Record(path, userId, entry =>
    {
        entry.Committed ??= ServerManifest(1);
        (entry.PhoneCommitted, entry.MovedAtCounter, entry.MovedAt) = (head, entry.Committed.Counter, at);
    });

    /// <summary>Records into the running host's anchor file, then has its anchor read the file again, as a restart would.</summary>
    public static void RecordInHost(IdentityHost host, Guid userId, Action<AnchorEntry> change)
    {
        Record(host.AnchorFile, userId, change);
        Reload(host.Factory.Services.GetRequiredService<ManifestAnchors>());
    }

    /// <summary>Has <paramref name="anchors"/> read its file again, as a restart would.</summary>
    public static void Reload(ManifestAnchors anchors)
    {
        var cache = typeof(ManifestAnchors).GetField("entries", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(cache);
        cache.SetValue(anchors, null);
    }
}
