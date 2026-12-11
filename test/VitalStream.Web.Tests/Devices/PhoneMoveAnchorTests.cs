// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Moves to phone keys the anchor recorded before moves were removed: read after a restart, for good until a reset. No new
/// move starts; the anchor file is written here as an earlier server left it.
/// </summary>
public sealed class PhoneMoveAnchorTests : IDisposable
{
    private readonly string directory =
        Path.Combine(Path.GetTempPath(), "vitalstream-move-anchor-" + Guid.NewGuid().ToString("N"));

    private readonly TestClock clock = new();

    private string FilePath => Path.Combine(directory, "anchors.json");

    [Fact]
    public void RecordedMove_IsReadAfterARestart_AndRefusesServerManifests()
    {
        var (userId, _, server) = Anchored();
        Record(userId, entry => (entry.PhoneCommitted, entry.MovedAtCounter, entry.MovedAt) = (Head(2), 1, clock.GetUtcNow()));

        var restarted = Open();

        Assert.True(restarted.IsMoved(userId));
        Assert.Equal(1, restarted.MovedAtCounterOf(userId));
        Assert.True(restarted.CheckPhone(userId, Head(2)));
        Assert.Null(restarted.Check(userId, server));
        Assert.Throws<InvalidOperationException>(() => restarted.Propose(userId, Signed(userId, 2)));
    }

    [Fact]
    public void Change2ProposedBeforehand_CompletesTheMoveWhenItsCommitShows()
    {
        var (userId, _, _) = Anchored();
        Record(userId, entry =>
        {
            entry.PhonePending.Add(Head(2));
            entry.PhoneMove = new PhoneMoveAnchor
            {
                MoveId = Guid.NewGuid(), Counter = 1, Hash = entry.Committed!.Hash, Until = clock.GetUtcNow() + TimeSpan.FromHours(1),
                Proposed = Head(2), ProposedAt = clock.GetUtcNow(),
            };
        });
        var restarted = Open();
        Assert.False(restarted.IsMoved(userId));

        restarted.ConfirmPhone(userId, Head(2));

        Assert.True(Open().IsMoved(userId));
        Assert.Equal(1, Open().MovedAtCounterOf(userId));
    }

    [Fact]
    public void Reset_ClearsTheMovedMark()
    {
        var (userId, _, _) = Anchored();
        Record(userId, entry => (entry.PhoneCommitted, entry.MovedAtCounter, entry.MovedAt) = (Head(2), 1, clock.GetUtcNow()));
        var anchors = Open();
        var now = clock.GetUtcNow();

        anchors.IntendResetRequest(userId, now);
        anchors.ConfirmResetRequest(userId, now);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);

        Assert.False(anchors.IsMoved(userId));
        Assert.True(anchors.HoldsNoManifest(userId));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static PhoneAnchor Head(long counter, string pin = "pin") =>
        new(
            counter,
            SHA256.HashData(BitConverter.GetBytes(counter)),
            SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pin + counter)));

    private (Guid UserId, ManifestAnchors Anchors, byte[] Server) Anchored(ManifestAnchors? anchors = null)
    {
        anchors ??= Open();
        var userId = Guid.NewGuid();
        var server = Signed(userId, 1);
        Assert.NotNull(anchors.Check(userId, server));
        return (userId, anchors, server);
    }

    // Changes the account's entry in the anchor file directly, as a server from before the removal wrote it.
    private void Record(Guid userId, Action<AnchorEntry> change)
    {
        var entries = DurableJsonFile.Read<AnchorEntry>(FilePath);
        change(entries[userId]);
        DurableJsonFile.Write(FilePath, entries);
    }

    private ManifestAnchors Open()
    {
        var options = Options.Create(new InstanceKeyOptions { AnchorFile = FilePath });
        var anchors = new ManifestAnchors(options, clock);
        anchors.CompleteStartCheck();
        return anchors;
    }
}
