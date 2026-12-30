// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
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
        anchors.CompleteStartCheck();
        var userId = Guid.NewGuid();
        var head = new PhoneAnchor(1, SHA256.HashData(BitConverter.GetBytes(1L)), SHA256.HashData(BitConverter.GetBytes(1001L)));
        Assert.True(anchors.RecordPhoneOptIn(userId, DateTimeOffset.UtcNow));
        var blocker = Path.Combine(directory, "not-a-directory");
        File.WriteAllText(blocker, string.Empty);

        settings.AnchorFile = Path.Combine(blocker, "anchors.json");
        Assert.ThrowsAny<IOException>(() => anchors.ProposePhone(userId, head, null));
        settings.AnchorFile = Path.Combine(directory, "anchors.json");

        Assert.True(anchors.HoldsPhoneOptInWithoutManifest(userId));
        anchors.ConfirmPhone(userId, head);
        Assert.False(anchors.CheckPhone(userId, head));
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void Begin_KeepsAFileAnotherHostWroteMeanwhile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vitalstream-anchor-" + Guid.NewGuid().ToString("N"));
        var options = Options.Create(new InstanceKeyOptions { AnchorFile = Path.Combine(directory, "anchors.json") });
        var slow = new ManifestAnchors(options, TimeProvider.System);
        Assert.False(slow.IsUsable());
        var fast = new ManifestAnchors(options, TimeProvider.System);
        fast.Begin();
        Assert.True(fast.IsUsable());
        Assert.False(fast.HoldsAccounts());
        Assert.True(fast.RecordPhoneOptIn(Guid.NewGuid(), DateTimeOffset.UtcNow));
        var written = File.ReadAllText(options.Value.AnchorFile);

        slow.Begin();

        Assert.Equal(written, File.ReadAllText(options.Value.AnchorFile));
        Assert.True(slow.HoldsAccounts());
        Assert.Single(Directory.GetFiles(directory));
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task WhileTheDatabaseIsUnreachable_TheAnchorStaysDoubtful_AndNothingIsWritten()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vitalstream-anchor-" + Guid.NewGuid().ToString("N"));
        await using (var factory = TestHost.Create("Production", ("VitalStream:Keys:AnchorFile", Path.Combine(directory, "anchors.json"))))
        {
            factory.StartServer();
            await Task.Delay(TimeSpan.FromSeconds(2));

            var anchors = factory.Services.GetRequiredService<ManifestAnchors>();
            Assert.True(anchors.IsLost);
            Assert.False(anchors.StartCheck.IsCompleted);
            Assert.False(Directory.Exists(directory));
        }
    }

    [PostgresFact]
    public async Task MissingFile_WhileAccountsExist_IsLogged_OrRefusesTheStartWhenConfigured()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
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

        Assert.True(host.Factory.Services.GetRequiredService<ManifestAnchors>().RecordPhoneOptIn(userId, host.Clock.GetUtcNow()));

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
