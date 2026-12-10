// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>An account that opted in to phone keys never takes a server manifest, proposed or found in the database.</summary>
public sealed class OptInAnchorTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-optin-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ServerManifest_IsRefusedAfterAnOptIn_EvenAfterARestart()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));

        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Signed(userId, 1)));
        Assert.Null(anchors.Check(userId, Signed(userId, 1)));
        Assert.True(anchors.HoldsNoManifest(userId));

        var restarted = Open();
        Assert.Throws<InvalidOperationException>(() => restarted.Propose(userId, Signed(userId, 1)));
        Assert.Null(restarted.Check(userId, Signed(userId, 1)));
        Assert.True(restarted.HoldsNoManifest(userId));
    }

    [Fact]
    public void AccountWithoutAnOptIn_StillTakesItsFirstServerManifest()
    {
        var anchors = Open();
        var proposed = Guid.NewGuid();
        var adopted = Guid.NewGuid();

        var manifest = Signed(proposed, 1);

        anchors.Propose(proposed, manifest);
        anchors.Confirm(proposed, manifest);

        Assert.NotNull(anchors.Check(proposed, manifest));
        Assert.NotNull(anchors.Check(adopted, Signed(adopted, 1)));
    }

    [Fact]
    public void ResetAlone_IsNoManifest_ButNoOptIn_UntilOneIsRecorded()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.NotNull(anchors.Check(userId, Signed(userId, 1)));
        var now = DateTimeOffset.UtcNow;
        anchors.IntendResetRequest(userId, now - TimeSpan.FromHours(72));
        anchors.ConfirmResetRequest(userId, now - TimeSpan.FromHours(72));
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);

        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.False(anchors.HoldsPhoneOptInWithoutManifest(userId));

        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        Assert.True(anchors.HoldsPhoneOptInWithoutManifest(userId));
        Assert.False(Open().HoldsPhoneOptInWithoutManifest(Guid.NewGuid()));
    }

    [Fact]
    public void ResetCarriedOut_KeepsAnOptInNeverUsed_AndTheAccountStillTakesNoServerManifest()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        anchors.IntendResetRequest(userId, now - TimeSpan.FromHours(72));
        anchors.ConfirmResetRequest(userId, now - TimeSpan.FromHours(72));
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);

        var restarted = Open();
        Assert.True(restarted.HoldsPhoneOptInWithoutManifest(userId));
        Assert.Null(restarted.Check(userId, Signed(userId, 1)));
        Assert.Throws<InvalidOperationException>(() => restarted.Propose(userId, Signed(userId, 1)));
    }

    [Fact]
    public void AfterAResetRecordedHere_AManifestFoundInTheRowIsNotAdopted()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        anchors.ProposePhone(userId, Head(1), null);
        anchors.ConfirmPhone(userId, Head(1));
        anchors.IntendResetRequest(userId, now - TimeSpan.FromHours(72));
        anchors.ConfirmResetRequest(userId, now - TimeSpan.FromHours(72));
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);

        // The used opt-in went with the reset (a new genesis needs a new one), but a planted server manifest is not taken.
        Assert.False(anchors.HoldsPhoneOptInWithoutManifest(userId));
        Assert.Null(anchors.Check(userId, Signed(userId, 1)));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static PhoneAnchor Head(long counter) =>
        new(counter, SHA256.HashData(BitConverter.GetBytes(counter)), SHA256.HashData(BitConverter.GetBytes(counter + 1000)));

    private ManifestAnchors Open()
    {
        var anchors = new ManifestAnchors(Options.Create(new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") }), TimeProvider.System);
        anchors.CompleteStartCheck();
        return anchors;
    }
}
