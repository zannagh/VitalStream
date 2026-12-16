// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class UploadBudgetTests
{
    [PostgresFact]
    public async Task FullAccount_Gets413WithOneNotice_UntilPurgedDataMakesRoom()
    {
        await using var host = IdentityHost.Start(("VitalStream:Uploads:AccountMaxSamples", "3"));
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        var first = await SealAsync(host, userId, 2);
        var second = await SealAsync(host, userId, 2);
        await UploadAsync(phone, first);
        await using (var context = host.Contexts.For(userId))
        {
            var user = await context.Users.AsNoTracking().SingleAsync();
            Assert.Equal(2, user.StoredSamples);
            Assert.Equal(first.Samples.Sum(s => (long)s.Ciphertext.Length), user.StoredBytes);
            var day = await context.UploadDays.AsNoTracking().SingleAsync();
            Assert.Equal((phone.DeviceId, 2L, user.StoredBytes), (day.DeviceId, day.Samples, day.Bytes));
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var refused = await PostAsync(phone, second);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
            Assert.Equal("86400", refused.Headers.GetValues("Retry-After").Single());
        }

        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "UploadLimitReached"));
        Assert.Contains("\"Budget\":\"AccountMaxSamples\"", host.Logs.Text, StringComparison.Ordinal);
        (await phone.SendAsync(HttpMethod.Post, "/sync/v1/deletes", body: new { uuids = first.Samples.Select(s => s.Uuid) })).Dispose();

        host.Clock.Advance(DeviceDeletes.UndoWindow + TimeSpan.FromMinutes(1));
        await host.Factory.Services.GetServices<IHostedService>().OfType<DeletedSamplePurge>().Single().PurgeOnceAsync(CancellationToken.None);
        Assert.Equal(2, (await UploadAsync(phone, second)).GetProperty("accepted").GetInt32());
    }

    [PostgresFact]
    public async Task DailyBudgets_OfDeviceAndAccount_Give429_UntilTheNextUtcDay()
    {
        await using var host = IdentityHost.Start(("VitalStream:Uploads:DeviceDailySamples", "3"), ("VitalStream:Uploads:AccountDailySamples", "4"));
        var (userId, browser, phone, genesis) = await PhoneSetupFlows.ReadyAsync(host);
        var batches = new List<BatchUpload>();
        for (var i = 0; i < 2; i++)
        {
            batches.Add(await SealAsync(host, userId, 2));
        }

        batches.Add(await SealAsync(host, userId, 1));

        await UploadAsync(phone, batches[0]);
        using (var refused = await PostAsync(phone, batches[1]))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            var untilMidnight = Math.Ceiling(UploadBudget.UntilTomorrow(host.Clock.GetUtcNow()).TotalSeconds);
            Assert.Equal(untilMidnight.ToString(System.Globalization.CultureInfo.InvariantCulture), refused.Headers.GetValues("Retry-After").Single());
        }

        Assert.Contains("\"Budget\":\"DeviceDailySamples\"", host.Logs.Text, StringComparison.Ordinal);

        // Only the pinned phone uploads to a phone-keyed account, so another device's samples today are put in place: the
        // phone is within its own budget (3), but the account has 4 of 4 already.
        using var other = await RecoveryFlows.AddRecoveryDeviceAsync(host, new MovedWithClients(userId, browser, phone, Guid.Empty, Guid.Empty, Guid.Empty, genesis));
        await using (var context = host.Contexts.For(userId))
        {
            context.UploadDays.Add(new UploadDay { UserId = userId, DeviceId = other.DeviceId, Day = DateOnly.FromDateTime(host.Clock.GetUtcNow().UtcDateTime), Samples = 2 });
            await context.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(phone, batches[2])).StatusCode);
        Assert.Contains("\"Budget\":\"AccountDailySamples\"", host.Logs.Text, StringComparison.Ordinal);
        host.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        Assert.Equal(2, (await UploadAsync(phone, batches[1])).GetProperty("accepted").GetInt32());
    }

    [Fact]
    public void Defaults_LetAHeavyWatchHistoryArriveWithinDays()
    {
        var limits = new UploadLimits();

        // 50 million samples of 700 bytes: within the account's cap, and at most 10 days of the device's daily budget.
        Assert.True(limits.AccountMaxSamples >= 50_000_000 && limits.AccountMaxBytes >= 50_000_000L * 700);
        Assert.True(50_000_000 / limits.DeviceDailySamples <= 10 && 50_000_000L * 700 / limits.DeviceDailyBytes <= 10);
        Assert.True(limits.AccountDailySamples >= limits.DeviceDailySamples && limits.AccountDailyBytes >= limits.DeviceDailyBytes);
    }

    private static async Task<BatchUpload> SealAsync(IdentityHost host, Guid userId, int count)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())]);
        dataKey.Dispose();
        return batch;
    }
}
