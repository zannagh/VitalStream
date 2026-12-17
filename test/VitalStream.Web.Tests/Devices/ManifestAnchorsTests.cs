// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The reset of an account whose anchor entry still holds the server manifest an earlier server anchored: due only after
/// a committed request and its delay, as for any account with keys, and never while the anchor file is lost.
/// </summary>
public sealed class ManifestAnchorsTests : IDisposable
{
    private static readonly TimeSpan Delay = TimeSpan.FromHours(72);

    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-anchor-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(directory, "anchors.json");

    [Fact]
    public void ResetOfAServerAnchoredAccount_IsDueOnlyAfterACommittedRequestAndItsDelay()
    {
        var (userId, anchors, now) = Anchored();

        Assert.False(anchors.IsResetDue(userId, now, Delay));
        anchors.IntendResetRequest(userId, now - Delay);
        Assert.False(anchors.IsResetDue(userId, now, Delay));
        anchors.ConfirmResetRequest(userId, now - Delay + TimeSpan.FromSeconds(1));
        Assert.False(anchors.IsResetDue(userId, now, Delay));
        anchors.ConfirmResetRequest(userId, now - Delay);
        Assert.True(anchors.IsResetDue(userId, now, Delay));
        Assert.True(Open().IsResetDue(userId, now, Delay));
    }

    [Fact]
    public void Reconcile_ConfirmsOrFinishesOnlyWhatTheDatabaseShows_AndDropsTheRest()
    {
        var (userId, anchors, now) = Anchored();
        var at = now - Delay - ManifestAnchors.IntentSettle;
        anchors.IntendResetRequest(userId, at);
        anchors.ReconcileReset(userId, at + Delay + TimeSpan.FromMilliseconds(1), keysGone: false, Delay, now);
        Assert.False(anchors.IsResetDue(userId, now, Delay));

        anchors.IntendResetRequest(userId, at);
        anchors.ReconcileReset(userId, at + Delay, keysGone: false, Delay, now);
        Assert.True(anchors.IsResetDue(userId, now, Delay));

        anchors.BeginReset(userId);
        anchors.ReconcileReset(userId, null, keysGone: false, Delay, now);
        Assert.False(anchors.HoldsNoManifest(userId));
        Assert.False(anchors.RecordPhoneOptIn(userId, now));

        anchors.BeginReset(userId);
        anchors.ReconcileReset(userId, null, keysGone: true, Delay, now);
        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
    }

    [Fact]
    public void LostAnchorFile_RefusesResets()
    {
        var (userId, anchors, now) = Anchored();
        Request(anchors, userId, now - Delay);
        anchors.MarkLost();

        Assert.True(anchors.IsLost);
        Assert.False(anchors.IsResetDue(userId, now, Delay));
    }

    [Fact]
    public void FileWrittenByAnEarlierServer_WithItsNewIdentityAllowance_StillLoads()
    {
        var userId = Guid.NewGuid();
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            FilePath,
            "{\"" + userId + "\":" + """{"Committed":null,"Pending":[],"KeysGoneAtCounter":0,"Allowance":{"ResetRequestedAt":"2026-01-01T00:00:00+00:00","ExpiresAt":"2026-01-15T00:00:00+00:00"}}}""");
        var anchors = Open();

        Assert.True(anchors.IsUsable());
        Assert.True(anchors.HoldsNoManifest(userId));
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
        Assert.True(Open().HoldsPhoneOptInWithoutManifest(userId));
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

    // An account whose server manifest 1 an earlier server anchored, the anchors, and now.
    private (Guid UserId, ManifestAnchors Anchors, DateTimeOffset Now) Anchored()
    {
        var userId = Guid.NewGuid();
        AnchorFileEntries.ServerAnchored(FilePath, userId);
        return (userId, Open(), DateTimeOffset.UtcNow);
    }

    private ManifestAnchors Open()
    {
        var anchors = new ManifestAnchors(Options.Create(new InstanceKeyOptions { AnchorFile = FilePath }), TimeProvider.System);
        anchors.CompleteStartCheck();
        return anchors;
    }
}
