// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;

namespace VitalStream.Web.Tests.Devices;

/// <summary>When the anchor agrees that an account without a stored manifest has none (<see cref="ManifestAnchors.HoldsNoManifest"/>).</summary>
public sealed class ManifestAbsenceTests : IDisposable
{
    private static readonly TimeSpan Delay = TimeSpan.FromHours(72);

    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-absence-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(directory, "anchors.json");

    [Fact]
    public void NeverAnchored_HoldsNoManifest_OnlyAfterAPhoneOptIn_AndOnceTheStartCheckRan()
    {
        var anchors = Open(startChecked: false);
        var userId = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
        Assert.False(anchors.HoldsNoManifest(userId));

        anchors.CompleteStartCheck();

        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(Open().HoldsNoManifest(userId));
    }

    [Fact]
    public void AccountTheAnchorNeverSaw_IsNotNoManifest()
    {
        // A dormant anchor: the database may hold a manifest that was never checked since the anchor file began.
        Assert.False(Open().HoldsNoManifest(Guid.NewGuid()));
    }

    [Fact]
    public void PhoneOptIn_IsRefusedWhileAServerManifestIsAnchored()
    {
        var userId = Guid.NewGuid();
        AnchorFileEntries.ServerAnchored(FilePath, userId);
        var anchors = Open();

        Assert.False(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
        Assert.False(anchors.HoldsNoManifest(userId));
    }

    [Fact]
    public void PhoneGenesisProposedAfterAReset_EndsTheResetsNoManifest()
    {
        var userId = Guid.NewGuid();
        AnchorFileEntries.ServerAnchored(FilePath, userId);
        var anchors = Open();
        var now = DateTimeOffset.UtcNow;
        Request(anchors, userId, now - Delay);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);
        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(anchors.RecordPhoneOptIn(userId, now));

        anchors.ProposePhone(userId, Head(1), null);

        Assert.False(anchors.HoldsNoManifest(userId));
    }

    [Fact]
    public void ServerManifestOnlyProposedByAnEarlierServer_BlocksTheOptIn_UntilAReset()
    {
        var userId = Guid.NewGuid();
        AnchorFileEntries.Record(FilePath, userId, entry => entry.Pending.Add(AnchorFileEntries.ServerManifest(2)));
        var anchors = Open();
        var now = DateTimeOffset.UtcNow;
        Assert.False(anchors.HoldsNoManifest(userId));
        Assert.False(anchors.RecordPhoneOptIn(userId, now));
        Assert.False(anchors.IsResetDue(userId, now, Delay));

        Request(anchors, userId, now - Delay);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);

        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        anchors.ProposePhone(userId, Head(1), null);
        anchors.ConfirmPhone(userId, Head(1));
        Assert.True(Open().CheckPhone(userId, Head(1)));
    }

    [Fact]
    public void CommittedManifestWithoutAReset_IsNotNoManifest()
    {
        var userId = Guid.NewGuid();
        AnchorFileEntries.ServerAnchored(FilePath, userId);
        var anchors = Open();

        Assert.False(anchors.HoldsNoManifest(userId));
    }

    [Fact]
    public void CarriedOutReset_HoldsNoManifest_UntilANewManifestIsProposed_AndAfterARestart()
    {
        var userId = Guid.NewGuid();
        AnchorFileEntries.ServerAnchored(FilePath, userId);
        var anchors = Open();
        var now = DateTimeOffset.UtcNow;
        Request(anchors, userId, now - Delay);
        Assert.False(anchors.HoldsNoManifest(userId));
        anchors.BeginReset(userId);
        Assert.False(anchors.HoldsNoManifest(userId));

        anchors.FinishReset(userId, now);

        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(Open().HoldsNoManifest(userId));
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        anchors.ProposePhone(userId, Head(1), null);
        Assert.False(anchors.HoldsNoManifest(userId));
        anchors.ConfirmPhone(userId, Head(1));
        Assert.False(anchors.HoldsNoManifest(userId));
    }

    [Fact]
    public void ResetFinishedByReconcile_HoldsNoManifest_OnlyWhenTheKeysAreGone()
    {
        var (kept, gone) = (Guid.NewGuid(), Guid.NewGuid());
        AnchorFileEntries.ServerAnchored(FilePath, kept);
        AnchorFileEntries.ServerAnchored(FilePath, gone);
        var anchors = Open();
        var now = DateTimeOffset.UtcNow;
        foreach (var userId in new[] { kept, gone })
        {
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
        var deleted = Guid.NewGuid();
        AnchorFileEntries.ServerAnchored(FilePath, deleted);
        var anchors = Open();
        var now = DateTimeOffset.UtcNow;
        anchors.IntendDeleteRequest(deleted, now);
        anchors.ConfirmDeleteRequest(deleted, now);
        anchors.BeginDelete(deleted, now);
        Assert.True(anchors.FinishDelete(deleted, now));

        var optedIn = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(optedIn, now));

        Assert.False(anchors.HoldsNoManifest(deleted));
        Assert.False(anchors.RecordPhoneOptIn(deleted, now));
        Assert.True(anchors.HoldsNoManifest(optedIn));
        anchors.MarkLost();
        Assert.False(anchors.HoldsNoManifest(optedIn));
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

    private static void Request(ManifestAnchors anchors, Guid userId, DateTimeOffset at)
    {
        anchors.IntendResetRequest(userId, at);
        anchors.ConfirmResetRequest(userId, at);
    }

    private ManifestAnchors Open(bool startChecked = true)
    {
        var anchors = new ManifestAnchors(Options.Create(new InstanceKeyOptions { AnchorFile = FilePath }), TimeProvider.System);
        if (startChecked)
        {
            anchors.CompleteStartCheck();
        }

        return anchors;
    }
}
