// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class AnchorFileTests
{
    [Fact]
    public void FailedWrite_LeavesTheAnchorInMemoryAsItWas()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vitalstream-anchor-" + Guid.NewGuid().ToString("N"));
        var settings = new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") };
        var anchors = new ManifestAnchors(Options.Create(settings), TimeProvider.System);
        var userId = Guid.NewGuid();
        var (one, two) = (ManifestAnchorsTests.Signed(userId, 1), ManifestAnchorsTests.Signed(userId, 2));
        Assert.NotNull(anchors.Check(userId, one));
        var blocker = Path.Combine(directory, "not-a-directory");
        File.WriteAllText(blocker, string.Empty);

        settings.AnchorFile = Path.Combine(blocker, "anchors.json");
        Assert.ThrowsAny<IOException>(() => anchors.Propose(userId, two));
        settings.AnchorFile = Path.Combine(directory, "anchors.json");

        Assert.Null(anchors.Check(userId, two));
        Assert.NotNull(anchors.Check(userId, one));
        Directory.Delete(directory, recursive: true);
    }

    [PostgresFact]
    public async Task MissingFile_WhileAccountsHaveManifests_IsLogged_OrRefusesTheStartWhenConfigured()
    {
        await using var host = IdentityHost.Start();
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, UnlockTests.Passphrase, Crypto.Wraps.KdfParameters.Floor, instance.QueueSigningPublicKey);
        var check = host.Factory.Services.GetServices<IHostedService>().OfType<AnchorFileCheck>().Single();

        Assert.True(await check.IsMissingAsync(CancellationToken.None));
        Assert.Contains("manifest anchor file is missing", host.Logs.Text, StringComparison.Ordinal);
        var strict = new AnchorFileCheck(
            host.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            host.Factory.Services.GetRequiredService<ManifestAnchors>(),
            Options.Create(new InstanceKeyOptions { AnchorFile = host.AnchorFile, RefuseStartWithoutAnchorFile = true }),
            NullLogger<AnchorFileCheck>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => strict.StartAsync(CancellationToken.None));

        await using (var context = host.Contexts.For(userId))
        {
            var manifest = (await context.Users.SingleAsync()).Manifest!;
            host.Factory.Services.GetRequiredService<ManifestAnchors>().Check(userId, manifest);
        }

        Assert.False(await check.IsMissingAsync(CancellationToken.None));
    }
}
