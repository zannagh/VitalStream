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

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal static byte[] Signed(Guid userId, long counter)
    {
        var (rootKey, user, groups) = SyntheticKeys.Create(userId);
        using var owned = rootKey;
        using var identity = rootKey.OpenPrivateKey(RootSealSlot.Identity(userId, 1), user.WrappedIdentityKey!);
        using var qsk = SigningKeys.Create();
        return ManifestSigner.Sign(ManifestRows.Build(user, counter, SigningKeys.PublicKeyBytes(qsk), groups, null), identity);
    }

    private ManifestAnchors Open() =>
        new(Options.Create(new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") }));
}
