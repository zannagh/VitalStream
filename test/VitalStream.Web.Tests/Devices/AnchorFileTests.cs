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
        await SyntheticKeys.SeedAsync(host.Contexts, userId, AccountSetupFlows.Passphrase, Crypto.Wraps.KdfParameters.Floor, instance.QueueSigningPublicKey);
        var check = host.Factory.Services.GetServices<IHostedService>().OfType<AnchorFileCheck>().Single();

        Assert.True(await check.IsMissingAsync(CancellationToken.None));
        Assert.Contains("manifest anchor file is missing", host.Logs.Text, StringComparison.Ordinal);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.IsLost);
        File.Delete(host.AnchorFile + ".lost");
        var lifetime = new StopRecorder();
        var strict = new AnchorFileCheck(
            host.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            anchors,
            Options.Create(new InstanceKeyOptions { AnchorFile = host.AnchorFile, RefuseStartWithoutAnchorFile = true }),
            lifetime,
            NullLogger<AnchorFileCheck>.Instance);
        await strict.StartAsync(CancellationToken.None);
        Assert.True(anchors.IsLost);
        await strict.ExecuteTask!;
        Assert.True(lifetime.Stopped);
        File.Delete(host.AnchorFile + ".lost");

        await using (var context = host.Contexts.For(userId))
        {
            var manifest = (await context.Users.SingleAsync()).Manifest!;
            host.Factory.Services.GetRequiredService<ManifestAnchors>().Check(userId, manifest);
        }

        // The running host keeps its doubt (the file was missing at its start); a host started with the file present has none.
        Assert.True(await check.IsMissingAsync(CancellationToken.None));
        File.Delete(host.AnchorFile + ".lost");
        var next = new AnchorFileCheck(
            host.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            anchors,
            Options.Create(new InstanceKeyOptions { AnchorFile = host.AnchorFile }),
            new StopRecorder(),
            NullLogger<AnchorFileCheck>.Instance);
        Assert.False(await next.IsMissingAsync(CancellationToken.None));
        Assert.False(anchors.IsLost);
    }

    private sealed class StopRecorder : IHostApplicationLifetime
    {
        public bool Stopped { get; private set; }

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => Stopped = true;
    }
}
