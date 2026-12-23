// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Devices.TakeoverScene;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A takeover beside other work: the old phone's requests let in just before its commit do nothing after it, a grant file
/// that cannot be written is caught up later, and one account's failure does not end the worker's pass for the others.
/// </summary>
public sealed class TakeoverConcurrencyTests
{
    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOldPhonesUploadAndLease_LetInBeforeTheCommit_DoNothingAfterIt(bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        Task<HttpStatusCode>? upload = null;
        Task<HttpResponseMessage>? lease = null;
        scene.Faults.Committing = async () =>
        {
            // Both pass the sign-in, then wait for the account's lock, which the takeover holds.
            upload = scene.UploadAsync(scene.Moved.Phone, scene.Moved.Change2.Manifest);
            lease = scene.Moved.Phone.GetAsync(WritesPath);
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            Assert.False(upload.IsCompleted || lease.IsCompleted);
        };
        Assert.Null(await scene.TakeOverAsync());

        Assert.NotEqual(HttpStatusCode.OK, await upload!);
        Assert.NotEqual(HttpStatusCode.OK, (await lease!).StatusCode);
        await using (var context = scene.Host.Contexts.For(scene.Moved.UserId))
        {
            Assert.Equal(0, await context.Samples.CountAsync());
        }

        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGrantFileThatCannotBeWrittenAfterTheCommit_IsCaughtUpLater(bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        var kept = await File.ReadAllBytesAsync(scene.Host.DeviceGrantFile);

        // A folder in its place: no write can replace it.
        File.Delete(scene.Host.DeviceGrantFile);
        Directory.CreateDirectory(scene.Host.DeviceGrantFile);
        Assert.NotNull(await scene.TakeOverAsync());
        Assert.True(scene.Grants.IsRecovery(scene.New.DeviceId, scene.Moved.UserId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.Moved.Phone.GetAsync(WritesPath)).StatusCode);

        // The anchor names the phone already, so the pin in the database does not matter any more.
        var pin = await scene.CorruptPinAndReviveAsync();
        Directory.Delete(scene.Host.DeviceGrantFile);
        await File.WriteAllBytesAsync(scene.Host.DeviceGrantFile, kept);
        await scene.RunWorkerAsync();
        Assert.Equal([scene.New.DeviceId], scene.NamedPhones());

        await scene.WritePinAsync(pin);
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresFact]
    public async Task OneAccountThatFails_DoesNotEndTheWorkersPass()
    {
        await using var scene = await StartAsync(handoff: true);
        await scene.StopAfterCommitAsync();

        // A due recovery of an account the database does not hold: ending it fails.
        var anchors = scene.Host.Factory.Services.GetRequiredService<ManifestAnchors>();
        anchors.RecordRecovery(Guid.NewGuid(), new PhoneRecoveryAnchor(new string('0', 64), Guid.NewGuid(), scene.Host.Clock.GetUtcNow() - TimeSpan.FromDays(2)));
        await scene.RunWorkerAsync();
        Assert.Equal([scene.New.DeviceId], scene.NamedPhones());
        Assert.Contains("Carrying out due recoveries failed", scene.Host.Logs.Text, StringComparison.Ordinal);
    }
}
