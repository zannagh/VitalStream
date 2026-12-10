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
    public void ResetOfAnAccountThatNeverUsedItsOptIn_KeepsIt_SoTheGenesisCanStillCome()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
        Reset(anchors, userId);

        // The account still waits for its first phone (a used opt-in goes with a reset: see the tests below).
        Assert.True(anchors.HoldsPhoneOptInWithoutManifest(userId));
        anchors.ProposePhone(userId, Head(1), null);

        Assert.False(anchors.HoldsNoManifest(userId));
    }

    [Fact]
    public void GenesisAfterAResetOfAnAnchoredAccount_NeedsAnOptIn_AndEndsTheResetsNoManifestOnceCommitted()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.NotNull(anchors.Check(userId, Signed(userId, 1)));
        Reset(anchors, userId);
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhone(userId, Head(1), null));
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));

        anchors.ProposePhone(userId, Head(1), null);
        anchors.ConfirmPhone(userId, Head(1));

        Assert.False(anchors.HoldsNoManifest(userId));
        Assert.False(Open().HoldsNoManifest(userId));
    }

    [Fact]
    public void ResetOfAPhoneChain_NeedsAnAnchoredRequest_ForgetsTheChain_AndHoldsNoManifestUntilANewGenesis()
    {
        var (userId, anchors) = WithGenesis();
        anchors.ProposePhone(userId, Head(2), Head(1));
        anchors.ConfirmPhone(userId, Head(2));
        anchors.ProposePhone(userId, Head(3), Head(2));
        var now = DateTimeOffset.UtcNow;

        // A due time set in the database alone does not reset an account whose only anchored keys are a phone chain.
        Assert.False(anchors.IsResetDue(userId, now, TimeSpan.FromHours(72)));
        Reset(anchors, userId);

        var restarted = Open();
        Assert.False(restarted.CheckPhone(userId, Head(2)));
        Assert.False(restarted.CheckPhone(userId, Head(3)));
        Assert.True(restarted.HoldsNoManifest(userId));
        Assert.Throws<InvalidOperationException>(() => restarted.ProposePhone(userId, Head(1, "new"), null));
        Assert.True(restarted.RecordPhoneOptIn(userId, now));
        restarted.ProposePhone(userId, Head(1, "new"), null);
        Assert.False(restarted.HoldsNoManifest(userId));
        restarted.ConfirmPhone(userId, Head(1, "new"));
        Assert.True(restarted.CheckPhone(userId, Head(1, "new")));
    }

    [Fact]
    public void ConfirmationArrivingAfterAReset_DoesNotBringTheForgottenHeadBack()
    {
        var (userId, anchors) = WithGenesis();
        anchors.ProposePhone(userId, Head(2), Head(1));

        // The upload committed, then the reset deleted its rows and finished before the upload confirmed.
        Reset(anchors, userId);
        anchors.ConfirmPhone(userId, Head(2));

        Assert.False(anchors.CheckPhone(userId, Head(2)));
        Assert.True(anchors.HoldsNoManifest(userId));

        // A head confirmed twice, or one never proposed, changes nothing either.
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
        anchors.ProposePhone(userId, Head(1, "new"), null);
        anchors.ConfirmPhone(userId, Head(1, "new"));
        anchors.ConfirmPhone(userId, Head(1, "new"));
        anchors.ConfirmPhone(userId, Head(5, "never"));
        Assert.True(Open().CheckPhone(userId, Head(1, "new")));
        Assert.False(Open().CheckPhone(userId, Head(5, "never")));
    }

    [Fact]
    public void ResetFinishedByReconcile_ForgetsThePhoneChain_OnlyWhenTheKeysAreGone()
    {
        var (kept, anchors) = WithGenesis();
        var gone = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(gone, DateTimeOffset.UtcNow));
        anchors.ProposePhone(gone, Head(1), null);
        anchors.ConfirmPhone(gone, Head(1));
        var now = DateTimeOffset.UtcNow;
        foreach (var userId in new[] { kept, gone })
        {
            anchors.IntendResetRequest(userId, now);
            anchors.ConfirmResetRequest(userId, now);
            anchors.BeginReset(userId);
        }

        anchors.ReconcileReset(kept, null, keysGone: false, TimeSpan.FromHours(72), now);
        anchors.ReconcileReset(gone, null, keysGone: true, TimeSpan.FromHours(72), now);

        Assert.True(anchors.CheckPhone(kept, Head(1)));
        Assert.False(anchors.HoldsNoManifest(kept));
        Assert.False(anchors.CheckPhone(gone, Head(1)));
        Assert.True(anchors.HoldsNoManifest(gone));
    }

    [Fact]
    public void InterruptedGenesis_IsTakenAgainWithTheSameAnchor_ButNotAnother()
    {
        var anchors = Open();
        var userId = Guid.NewGuid();
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));

        // Proposed, then the commit failed: nothing confirms it, and the database does not show it.
        anchors.ProposePhone(userId, Head(1), null);

        var restarted = Open();
        Assert.Throws<InvalidOperationException>(() => restarted.ProposePhone(userId, Head(1, "other"), null));
        restarted.ProposePhone(userId, Head(1), null);
        restarted.ConfirmPhone(userId, Head(1));
        Assert.True(restarted.CheckPhone(userId, Head(1)));
        Assert.Throws<InvalidOperationException>(() => restarted.ProposePhone(userId, Head(1), null));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void Reset(ManifestAnchors anchors, Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        anchors.IntendResetRequest(userId, now);
        anchors.ConfirmResetRequest(userId, now);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);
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
