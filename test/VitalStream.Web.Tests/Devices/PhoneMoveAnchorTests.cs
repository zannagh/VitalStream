// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The anchor of a move to phone keys: noted at the start, bound to the committed server manifest, moved for good.
/// </summary>
public sealed class PhoneMoveAnchorTests : IDisposable
{
    private readonly string directory =
        Path.Combine(Path.GetTempPath(), "vitalstream-move-anchor-" + Guid.NewGuid().ToString("N"));

    private readonly TestClock clock = new();

    [Fact]
    public void Move_IsBoundToTheCommittedServerManifest_AndOnlyItsChange2BecomesTheFirstPhoneHead()
    {
        var (userId, anchors, server) = Anchored();
        var moveId = Guid.NewGuid();

        var bound = anchors.RecordPhoneMove(userId, moveId, clock.GetUtcNow() + TimeSpan.FromHours(1));

        Assert.Equal(1, bound!.Value.Counter);
        Assert.Equal(SHA256.HashData(server), bound.Value.Hash);
        var now = clock.GetUtcNow();
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhoneMove(userId, Guid.NewGuid(), Head(2), now));
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhone(userId, Head(2), null));
        anchors.ProposePhoneMove(userId, moveId, Head(2), clock.GetUtcNow());
        anchors.ProposePhoneMove(userId, moveId, Head(2), clock.GetUtcNow());
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhoneMove(userId, moveId, Head(2, "other"), now));
        Assert.False(anchors.CancelPhoneMove(userId, moveId));
        Assert.False(anchors.IsMoved(userId));

        anchors.ConfirmPhone(userId, Head(2));

        var restarted = Open();
        Assert.True(restarted.IsMoved(userId));
        Assert.True(restarted.CheckPhone(userId, Head(2)));
        Assert.Null(restarted.Check(userId, server));
        Assert.Throws<InvalidOperationException>(() => restarted.Propose(userId, Signed(userId, 2)));
        Assert.Null(restarted.RecordPhoneMove(userId, Guid.NewGuid(), clock.GetUtcNow() + TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Move_IsNotNotedWithoutACommittedServerManifest_OrWhileSomethingIsProposed_AndCanBeCancelledBeforeItsChange2()
    {
        var anchors = Open();
        var until = clock.GetUtcNow() + TimeSpan.FromHours(1);
        Assert.Null(anchors.RecordPhoneMove(Guid.NewGuid(), Guid.NewGuid(), until));

        var (userId, _, _) = Anchored(anchors);
        anchors.Propose(userId, Signed(userId, 2));
        Assert.Null(anchors.RecordPhoneMove(userId, Guid.NewGuid(), until));
        anchors.Confirm(userId, Signed(userId, 2));

        var moveId = Guid.NewGuid();
        Assert.NotNull(anchors.RecordPhoneMove(userId, moveId, until));
        Assert.True(anchors.CancelPhoneMove(userId, moveId));
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhoneMove(userId, moveId, Head(3), clock.GetUtcNow()));
    }

    [Fact]
    public void Change2WhoseCommitNeverShowed_BlocksServerManifestsWhileTheMoveLasts_ThenGives()
    {
        var (userId, anchors, _) = Anchored();
        var moveId = Guid.NewGuid();
        Assert.NotNull(anchors.RecordPhoneMove(userId, moveId, clock.GetUtcNow() + TimeSpan.FromHours(1)));
        anchors.ProposePhoneMove(userId, moveId, Head(2), clock.GetUtcNow());

        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Signed(userId, 2)));
        clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhoneMove(userId, moveId, Head(2), clock.GetUtcNow()));
        anchors.Propose(userId, Signed(userId, 2));
        anchors.Confirm(userId, Signed(userId, 2));

        Assert.False(anchors.CheckPhone(userId, Head(2)));
        Assert.False(anchors.IsMoved(userId));
    }

    [Fact]
    public void Reset_ClearsTheMovedMark()
    {
        var (userId, anchors, _) = Anchored();
        var moveId = Guid.NewGuid();
        Assert.NotNull(anchors.RecordPhoneMove(userId, moveId, clock.GetUtcNow() + TimeSpan.FromHours(1)));
        anchors.ProposePhoneMove(userId, moveId, Head(2), clock.GetUtcNow());
        anchors.ConfirmPhone(userId, Head(2));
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

    private ManifestAnchors Open()
    {
        var options = Options.Create(new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") });
        var anchors = new ManifestAnchors(options, clock);
        anchors.CompleteStartCheck();
        return anchors;
    }
}
