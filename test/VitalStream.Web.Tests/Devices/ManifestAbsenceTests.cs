// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>When the anchor agrees that an account without a stored manifest has none (<see cref="ManifestAnchors.HoldsNoManifest"/>).</summary>
public sealed class ManifestAbsenceTests : IDisposable
{
    private static readonly TimeSpan Delay = TimeSpan.FromHours(72);

    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-absence-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void NeverAnchored_HoldsNoManifest_OnlyOnceTheStartCheckRan()
    {
        var anchors = Open(startChecked: false);
        Assert.False(anchors.HoldsNoManifest(Guid.NewGuid()));

        anchors.CompleteStartCheck();

        Assert.True(anchors.HoldsNoManifest(Guid.NewGuid()));
    }

    [Fact]
    public void CommittedManifestWithoutAReset_IsNotNoManifest()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.NotNull(anchors.Check(userId, Signed(userId, 1)));

        Assert.False(anchors.HoldsNoManifest(userId));
    }

    [Fact]
    public void CarriedOutReset_HoldsNoManifest_UntilANewManifestIsProposed_AndAfterARestart()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.NotNull(anchors.Check(userId, Signed(userId, 1)));
        var now = DateTimeOffset.UtcNow;
        Request(anchors, userId, now - Delay);
        Assert.False(anchors.HoldsNoManifest(userId));
        anchors.BeginReset(userId);
        Assert.False(anchors.HoldsNoManifest(userId));

        anchors.FinishReset(userId, now);

        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(Open().HoldsNoManifest(userId));
        var renewed = Fresh(userId, 3, epoch: 2);
        anchors.Propose(userId, renewed);
        Assert.False(anchors.HoldsNoManifest(userId));
        anchors.Confirm(userId, renewed);
        Assert.False(anchors.HoldsNoManifest(userId));
    }

    [Fact]
    public void ResetFinishedByReconcile_HoldsNoManifest_OnlyWhenTheKeysAreGone()
    {
        var anchors = Open();
        var (kept, gone) = (Guid.NewGuid(), Guid.NewGuid());
        var now = DateTimeOffset.UtcNow;
        foreach (var userId in new[] { kept, gone })
        {
            Assert.NotNull(anchors.Check(userId, Signed(userId, 1)));
            Request(anchors, userId, now - Delay);
            anchors.BeginReset(userId);
        }

        anchors.ReconcileReset(kept, null, keysGone: false, Delay, now);
        anchors.ReconcileReset(gone, null, keysGone: true, Delay, now);

        Assert.False(anchors.HoldsNoManifest(kept));
        Assert.True(anchors.HoldsNoManifest(gone));
    }

    [Fact]
    public void LostAnchorFile_OrDeletedAccount_IsNeverNoManifest()
    {
        var anchors = Open();
        var deleted = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Assert.NotNull(anchors.Check(deleted, Signed(deleted, 1)));
        anchors.IntendDeleteRequest(deleted, now);
        anchors.ConfirmDeleteRequest(deleted, now);
        anchors.BeginDelete(deleted, now);
        Assert.True(anchors.FinishDelete(deleted, now));

        Assert.False(anchors.HoldsNoManifest(deleted));
        Assert.True(anchors.HoldsNoManifest(Guid.NewGuid()));
        anchors.MarkLost();
        Assert.False(anchors.HoldsNoManifest(Guid.NewGuid()));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void Request(ManifestAnchors anchors, Guid userId, DateTimeOffset at)
    {
        anchors.IntendResetRequest(userId, at);
        anchors.ConfirmResetRequest(userId, at);
    }

    private ManifestAnchors Open(bool startChecked = true)
    {
        var anchors = new ManifestAnchors(Options.Create(new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") }), TimeProvider.System);
        if (startChecked)
        {
            anchors.CompleteStartCheck();
        }

        return anchors;
    }
}
