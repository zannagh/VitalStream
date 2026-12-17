// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;

namespace VitalStream.Web.Tests.Devices;

/// <summary>An account's opt-in to phone keys: what it records, and what a reset keeps or clears of it.</summary>
public sealed class OptInAnchorTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-optin-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(directory, "anchors.json");

    [Fact]
    public void OptIn_HoldsNoManifest_EvenAfterARestart()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));

        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(Open().HoldsNoManifest(userId));
        Assert.True(Open().HoldsPhoneOptInWithoutManifest(userId));
    }

    [Fact]
    public void ResetAlone_IsNoManifest_ButNoOptIn_UntilOneIsRecorded()
    {
        var userId = Guid.NewGuid();
        AnchorFileEntries.ServerAnchored(FilePath, userId);
        var anchors = Open();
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
    public void ResetCarriedOut_KeepsAnOptInNeverUsed()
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
    }

    [Fact]
    public void ResetOfAPhoneChain_ClearsTheUsedOptIn()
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

        // The used opt-in went with the reset: a new genesis needs a new one.
        Assert.False(anchors.HoldsPhoneOptInWithoutManifest(userId));
        Assert.True(anchors.HoldsNoManifest(userId));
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
        var anchors = new ManifestAnchors(Options.Create(new InstanceKeyOptions { AnchorFile = FilePath }), TimeProvider.System);
        anchors.CompleteStartCheck();
        return anchors;
    }
}
