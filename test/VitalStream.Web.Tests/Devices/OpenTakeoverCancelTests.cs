// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Devices.TakeoverScene;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A takeover whose commit never answered while the stored pin is unreadable: the owner's cancel says that the recovery
/// device must go as well, and removing it ends its rights whatever the database says of it. A freeze is announced though its
/// caller left, and an unreadable pin alone changes nothing at sign-in.
/// </summary>
public sealed class OpenTakeoverCancelTests
{
    private const string FreezePage = "/security/freeze";

    [PostgresFact]
    public async Task CancellingThroughTheApi_SaysThatTheTakeoverIsStillOpen()
    {
        await using var scene = await OpenAsync();
        using var browser = await IdentityFlows.SignedInAsync(scene.Host, scene.Moved.UserId);
        using var cancelled = await browser.DeleteAsync("/account/recovery");

        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal("takeover_open", (await cancelled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        var anchors = scene.Host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.Null(anchors.RecoveryOf(scene.Moved.UserId));
        Assert.True(anchors.HoldsOpenTakeover(scene.Moved.UserId));
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePageAsksToRemoveTheDevice_AndThatStopsIt_AlsoWithItsRowHidden(bool hidden)
    {
        await using var scene = await OpenAsync();
        using var browser = await IdentityFlows.SignedInAsync(scene.Host, scene.Moved.UserId);
        if (hidden)
        {
            await SetRevokedAsync(scene, scene.Host.Clock.GetUtcNow());
        }

        var cancelled = await browser.SubmitAsync(FreezePage, "cancel-recovery");
        Assert.Contains("Remove the recovery device below as well", cancelled.Text, StringComparison.Ordinal);
        Assert.Contains("A recovery device is paired", cancelled.Text, StringComparison.Ordinal);
        await browser.SubmitAsync(FreezePage, "remove-recovery-device");
        Assert.DoesNotContain("A recovery device is paired", (await browser.OpenAsync(FreezePage)).Text, StringComparison.Ordinal);

        // The writer completes the takeover after all.
        await SetRevokedAsync(scene, null);
        await scene.WriteTakeoverIntoTheDatabaseAsync();
        await scene.RunWorkerAsync();
        Assert.DoesNotContain(scene.New.DeviceId, scene.NamedPhones());
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.New.GetAsync(WritesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await scene.UploadAsync(scene.New, scene.Next));
    }

    [PostgresFact]
    public async Task AFreezeWhoseCallerLeavesWhileItWaits_IsStillAnnounced()
    {
        await using var scene = await StartAsync(handoff: true);
        var userId = scene.Moved.UserId;
        await using var scope = scene.Host.Factory.Services.CreateAsyncScope();
        var freeze = scope.ServiceProvider.GetRequiredService<PhoneKeysFreeze>();
        var anchors = scene.Host.Factory.Services.GetRequiredService<ManifestAnchors>();
        using var caller = new CancellationTokenSource();
        Task<DateTimeOffset?> frozen;
        await using (var holder = scene.Host.Contexts.For(userId))
        {
            await using var held = await holder.Database.BeginTransactionAsync();
            await holder.Database.ExecuteSqlAsync($"SELECT 1 FROM users WHERE id = {userId} FOR UPDATE");
            frozen = freeze.FreezeAsync(userId, caller.Token);
            for (var i = 0; i < 100 && anchors.PhoneFrozenUntil(userId, scene.Host.Clock.GetUtcNow()) is null; i++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50));
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300));
            Assert.False(frozen.IsCompleted);
            await caller.CancelAsync();
            await held.CommitAsync();
        }

        Assert.NotNull(await frozen);
        await using var context = scene.Host.Contexts.For(userId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.PhoneKeysFrozen));
    }

    [PostgresFact]
    public async Task ATakeoverCommittingBetweenTheTwoReads_IsNotTakenForUnclear()
    {
        await using var scene = await StartAsync(handoff: true);
        Assert.NotNull(await scene.TakeOverAsync(CommitFault.Unanswered));
        await using var scope = scene.Host.Factory.Services.CreateAsyncScope();
        var settlement = scope.ServiceProvider.GetRequiredService<TakeoverSettlement>();
        var unclear = true;
        scene.Faults.BeforeSecondCommand = scene.WriteTakeoverIntoTheDatabaseAsync;
        Assert.Null(await scene.Faults.RunAsync(CommitFault.None, 0, async token => unclear = await settlement.IsUnclearAsync(scene.Moved.UserId, token)));
        Assert.Null(scene.Faults.BeforeSecondCommand);
        Assert.False(unclear);
    }

    [PostgresFact]
    public async Task AnUnreadablePinWithoutATakeover_ChangesNothingAtSignIn_NorOnThePages()
    {
        await using var scene = await StartAsync(handoff: true);
        using var browser = await IdentityFlows.SignedInAsync(scene.Host, scene.Moved.UserId);
        string[] pages = ["/", "/security", FreezePage, "/devices"];
        string[] paths = [WritesPath, "/sync/v1/notices"];
        var before = await StatusesAsync();
        Assert.All(before, status => Assert.Equal(HttpStatusCode.OK, status));

        await scene.WritePinAsync([1, 2, 3]);
        Assert.Equal(before, await StatusesAsync());

        async Task<List<HttpStatusCode>> StatusesAsync()
        {
            var statuses = new List<HttpStatusCode>();
            foreach (var page in pages)
            {
                statuses.Add((await browser.GetAsync(page)).StatusCode);
            }

            foreach (var path in paths)
            {
                statuses.Add((await scene.Moved.Phone.GetAsync(path)).StatusCode);
            }

            return statuses;
        }
    }

    // A recovery whose commit never answered, and then the pin made unreadable.
    private static async Task<TakeoverScene> OpenAsync()
    {
        var scene = await StartAsync(handoff: false);
        Assert.NotNull(await scene.TakeOverAsync(CommitFault.Unanswered));
        await scene.WritePinAsync([1, 2, 3]);
        return scene;
    }

    private static async Task SetRevokedAsync(TakeoverScene scene, DateTimeOffset? at)
    {
        await using var context = scene.Host.Contexts.For(scene.Moved.UserId);
        await context.Devices.Where(d => d.Id == scene.New.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, at));
    }
}
