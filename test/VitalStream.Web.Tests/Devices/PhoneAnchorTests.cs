// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The anchor of phone-signed manifests: genesis only while the anchor holds no manifest, then one head at a time.</summary>
public sealed class PhoneAnchorTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-phone-anchor-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Genesis_IsAnchoredOnlyAfterTheOptIn_AndOnlyOnce()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhone(userId, Head(1), null));
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));

        anchors.ProposePhone(userId, Head(1), null);

        // A second genesis cannot be raced in: the first one is proposed, so the anchor no longer holds "no manifest".
        Assert.False(anchors.HoldsNoManifest(userId));
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhone(userId, Head(1, "other"), null));
        anchors.ConfirmPhone(userId, Head(1));
        Assert.True(anchors.CheckPhone(userId, Head(1)));
        Assert.False(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void NextHead_MustBuildOnTheCommittedOne_AndOlderOrUnknownHeadsAreNotVouchedFor()
    {
        var (userId, anchors) = WithGenesis();

        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhone(userId, Head(3), Head(2)));
        anchors.ProposePhone(userId, Head(2), Head(1));
        anchors.ConfirmPhone(userId, Head(2));

        var restarted = Open();
        Assert.True(restarted.CheckPhone(userId, Head(2)));
        Assert.False(restarted.CheckPhone(userId, Head(1)));
        Assert.False(restarted.CheckPhone(userId, Head(2, "other pin")));
        Assert.Throws<InvalidOperationException>(() => restarted.ProposePhone(userId, Head(3), Head(1)));
    }

    [Fact]
    public void ProposedHead_IsPromotedWhenTheDatabaseShowsIt_EvenWithoutConfirm()
    {
        var (userId, anchors) = WithGenesis();
        anchors.ProposePhone(userId, Head(2), Head(1));

        Assert.True(anchors.CheckPhone(userId, Head(1)));
        Assert.True(anchors.CheckPhone(userId, Head(2)));

        Assert.False(anchors.CheckPhone(userId, Head(1)));
        anchors.ProposePhone(userId, Head(3), Head(2));
    }

    [Fact]
    public void GenesisAfterAReset_NeedsNoOptIn_ButEndsTheResetsNoManifest()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.NotNull(anchors.Check(userId, Signed(userId, 1)));
        var now = DateTimeOffset.UtcNow;
        anchors.IntendResetRequest(userId, now);
        anchors.ConfirmResetRequest(userId, now);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);

        anchors.ProposePhone(userId, Head(1), null);

        Assert.False(anchors.HoldsNoManifest(userId));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static PhoneAnchor Head(long counter, string pin = "pin") =>
        new(counter, SHA256.HashData(BitConverter.GetBytes(counter)), SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pin + counter)));

    private (Guid UserId, ManifestAnchors Anchors) WithGenesis()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
        anchors.ProposePhone(userId, Head(1), null);
        anchors.ConfirmPhone(userId, Head(1));
        return (userId, anchors);
    }

    private ManifestAnchors Open()
    {
        var anchors = new ManifestAnchors(Options.Create(new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") }), TimeProvider.System);
        anchors.CompleteStartCheck();
        return anchors;
    }
}
