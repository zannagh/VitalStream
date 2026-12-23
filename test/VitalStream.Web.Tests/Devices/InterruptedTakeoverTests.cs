// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A takeover interrupted anywhere, by a recovery or a handoff, leaves exactly one working phone: the old one until the
/// commit, the new one after it, also when the server stopped between the commit and the grant file. A database writer
/// gains nothing from an interruption.
/// </summary>
public sealed class InterruptedTakeoverTests
{
    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelledAtAnyCommand_TheOldPhoneWorksOn_OrTheNewOneTookOver(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        var interrupted = 0;
        for (var command = 1; ; command++)
        {
            Assert.InRange(command, 1, 60);
            if (await scene.TakeOverAsync(cancelAtCommand: command) is null)
            {
                break;
            }

            interrupted++;
            await scene.AssertOldPhoneWorksOnAsync();
        }

        Assert.True(interrupted > 0);
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedCommit_LeavesTheOldPhone_AndTheRetryTakesOver(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        Assert.NotNull(await scene.TakeOverAsync(CommitFault.Before));
        await scene.AssertOldPhoneWorksOnAsync();

        Assert.Null(await scene.TakeOverAsync());
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACommitWhoseAnswerWasLost_IsATakeover(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        Assert.Null(await scene.TakeOverAsync(CommitFault.After));
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppedAfterTheCommit_TheNewPhonesNextRequestFinishesIt_EvenAfterItsWeek(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        await scene.StopAfterCommitAsync();
        scene.Host.Clock.Advance(RecoveryDevicePolicy.Lifetime + TimeSpan.FromDays(1));
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppedAfterTheCommit_TheWorkerFinishesIt_AndCallsNoRecoveryStale(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        await scene.StopAfterCommitAsync();
        await scene.Host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None);

        Assert.False(scene.Grants.IsRecovery(scene.New.DeviceId, scene.Moved.UserId));
        Assert.DoesNotContain(scene.Grants.GrantedBefore(DateTimeOffset.MaxValue), g => g.DeviceId == scene.Moved.Phone.DeviceId);
        await using (var context = scene.Host.Contexts.For(scene.Moved.UserId))
        {
            var kinds = await context.Notices.Select(n => n.Kind).ToListAsync();
            Assert.Single(kinds, handoff ? NoticeKind.PhoneReplaced : NoticeKind.RecoveryDone);
            Assert.DoesNotContain(NoticeKind.RecoveryStale, kinds);
        }

        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppedAfterTheCommit_AnOldPhoneADatabaseWriterRevives_DoesNothing(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        await scene.StopAfterCommitAsync();
        await using (var context = scene.Host.Contexts.For(scene.Moved.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, (DateTimeOffset?)null));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.Moved.Phone.GetAsync(TakeoverScene.WritesPath)).StatusCode);
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppedAfterTheCommit_NeitherTheWebNorALateCancelRemovesTheNewPhone(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        await scene.StopAfterCommitAsync();
        Assert.Equal(0, await scene.RemoveOnTheWebAsync());

        // The app keeps its signed change only when it hears that nothing waits.
        Assert.Equal(HttpStatusCode.NotFound, (await scene.New.SendAsync(HttpMethod.Delete, RecoveryFlows.RecoveryPath)).StatusCode);
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AfterAFailedCommit_ADatabaseWriterCannotFinishTheTakeover(bool handoff)
    {
        await using var scene = await TakeoverScene.StartAsync(handoff);
        Assert.NotNull(await scene.TakeOverAsync(CommitFault.Before));
        await scene.WriteTakeoverIntoTheDatabaseAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await scene.New.GetAsync(TakeoverScene.WritesPath)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, await scene.UploadAsync(scene.New, scene.Next));
        Assert.True(scene.Grants.IsRecovery(scene.New.DeviceId, scene.Moved.UserId));
    }

    [PostgresFact]
    public async Task AHandoffSentAgainByThePhoneThatTookOver_Succeeds_AndOnlyThatOne()
    {
        await using var scene = await TakeoverScene.StartAsync(handoff: true);
        await scene.StopAfterCommitAsync();
        for (var i = 0; i < 2; i++)
        {
            using var again = await scene.New.SendAsync(HttpMethod.Post, TakeoverScene.ChangePath, body: scene.Body);
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.Moved.Phone.SendAsync(HttpMethod.Post, TakeoverScene.ChangePath, body: scene.Body)).StatusCode);
        await scene.AssertNewPhoneTookOverAsync();
        await using var context = scene.Host.Contexts.For(scene.Moved.UserId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.PhoneReplaced));
    }
}
