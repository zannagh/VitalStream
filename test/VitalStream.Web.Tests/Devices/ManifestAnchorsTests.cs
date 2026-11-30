// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Web.Tests.Accounts;

namespace VitalStream.Web.Tests.Devices;

public sealed class ManifestAnchorsTests : IDisposable
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (RootKey RootKey, Core.Entities.User User, List<Core.Entities.GroupKey> Groups)> Keys = new();

    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-anchor-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Anchor_VouchesForTheCommittedOrAProposedManifest_NeverForAnOlderOne_AndSurvivesARestart()
    {
        var userId = Guid.NewGuid();
        var (one, two, three) = (Signed(userId, 1), Signed(userId, 2), Signed(userId, 3));
        var anchors = Open();

        Assert.NotNull(anchors.Check(userId, one));
        anchors.Propose(userId, two);
        Assert.NotNull(anchors.Check(userId, one));
        Assert.Equal(2, anchors.Check(userId, two)!.Counter);
        Assert.Null(anchors.Check(userId, one));
        anchors.Propose(userId, three);
        anchors.Confirm(userId, three);

        var restarted = Open();
        Assert.Null(restarted.Check(userId, two));
        Assert.Equal(1, restarted.Check(userId, three)!.KeyEpoch);
        Assert.Equal(1, restarted.Check(userId, three)!.GroupEpochs["activity"]);
    }

    [Fact]
    public void NewIdentityKeyWithoutCrossSignature_IsAnchoredOnlyOnceAfterAResetRequestedHereAndItsDelay()
    {
        var userId = Guid.NewGuid();
        var anchors = Open();
        Assert.NotNull(anchors.Check(userId, Signed(userId, 1)));
        var now = DateTimeOffset.UtcNow;

        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Fresh(userId, 2, epoch: 2)));
        Assert.False(anchors.TryCarryOutReset(userId, now, TimeSpan.FromHours(72)));
        anchors.RequestReset(userId, now - TimeSpan.FromHours(71));
        Assert.False(anchors.TryCarryOutReset(userId, now, TimeSpan.FromHours(72)));
        anchors.CancelReset(userId);
        anchors.RequestReset(userId, now - TimeSpan.FromHours(72));
        Assert.True(anchors.TryCarryOutReset(userId, now, TimeSpan.FromHours(72)));

        var renewed = Fresh(userId, 3, epoch: 2);
        anchors.Propose(userId, renewed);
        anchors.Confirm(userId, renewed);
        Assert.NotNull(anchors.Check(userId, renewed));
        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Fresh(userId, 4, epoch: 3)));
        Assert.Throws<InvalidOperationException>(() => Open().Propose(userId, Fresh(userId, 4, epoch: 3)));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // One identity key per account, as a real account keeps between manifests of a key epoch.
    internal static byte[] Signed(Guid userId, long counter)
    {
        var (rootKey, user, groups) = Keys.GetOrAdd(userId, SyntheticKeys.Create);
        using var identity = rootKey.OpenPrivateKey(RootSealSlot.Identity(userId, 1), user.WrappedIdentityKey!);
        using var qsk = SigningKeys.Create();
        return ManifestSigner.Sign(ManifestRows.Build(user, counter, SigningKeys.PublicKeyBytes(qsk), groups, null), identity);
    }

    // A manifest under a brand-new identity key in key epoch <paramref name="epoch"/>, without a cross-signature (as after a reset).
    private static byte[] Fresh(Guid userId, long counter, int epoch)
    {
        var (rootKey, user, groups) = SyntheticKeys.Create(userId);
        using var owned = rootKey;
        using var identity = rootKey.OpenPrivateKey(RootSealSlot.Identity(userId, 1), user.WrappedIdentityKey!);
        using var qsk = SigningKeys.Create();
        user.KeyEpoch = epoch;
        return ManifestSigner.Sign(ManifestRows.Build(user, counter, SigningKeys.PublicKeyBytes(qsk), groups, null), identity);
    }

    private ManifestAnchors Open() =>
        new(Options.Create(new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") }), TimeProvider.System);
}
