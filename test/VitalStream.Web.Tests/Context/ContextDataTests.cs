// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Context;

[Trait("Db", "Postgres")]
public sealed class ContextDataTests
{
    private const string LocationType = "VitalStreamContextLocation";

    [PostgresFact]
    public async Task ANewAccount_RefusesContextUploads_UntilTheOwnerTurnsThemOn_AndAgainAfterTurningThemOff()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "location", type: LocationType);
        using var owned = dataKey;

        Assert.Equal(HttpStatusCode.Locked, (await PostAsync(phone, batch)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/enable")).StatusCode);
        Assert.Equal(1, (await UploadAsync(phone, batch)).GetProperty("accepted").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/disable")).StatusCode);
        var (second, secondKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "location", type: LocationType);
        using var alsoOwned = secondKey;

        Assert.Equal(HttpStatusCode.Locked, (await PostAsync(phone, second)).StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Samples.CountAsync());
    }

    [PostgresFact]
    public async Task TheSwitchIsOffByDefault_AndHealthGroupsAreNeverAffectedByIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        using var owned = dataKey;

        var state = await host.Factory.Services.CreateScope().ServiceProvider.GetRequiredService<ContextData>()
            .StateAsync(userId, CancellationToken.None);

        Assert.False(state.Enabled);
        Assert.Equal(1, (await UploadAsync(phone, batch)).GetProperty("accepted").GetInt32());
    }

    [PostgresFact]
    public async Task Deleting_MarksEveryContextSampleDeletedPastTheUndoWindow_AndLeavesHealthSamples()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await browser.PostAsync("/account/context/enable");
        var (health, healthKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        var (place, placeKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid(), Guid.NewGuid()], group: "location", type: LocationType);
        var (event1, eventKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "device", type: "VitalStreamContextWifi");
        using var k1 = healthKey;
        using var k2 = placeKey;
        using var k3 = eventKey;
        foreach (var batch in new[] { health, place, event1 })
        {
            await UploadAsync(phone, batch);
        }

        var answer = await browser.PostForJsonAsync("/account/context/delete");

        Assert.Equal(3, answer.GetProperty("deleted").GetInt32());
        await using var context = host.Contexts.For(userId);
        var rows = await context.Samples.AsNoTracking().ToListAsync();
        Assert.Equal(3, rows.Count(s => s.DeletedAt is not null));
        Assert.All(rows.Where(s => s.DeletedAt is not null), s => Assert.True(s.DeletedAt <= host.Clock.GetUtcNow() - TimeSpan.FromDays(7)));
        Assert.Single(rows, s => s.DeletedAt is null);
    }

    [Theory]
    [InlineData(LocationType)]
    [InlineData("VitalStreamContextWifi")]
    [InlineData("VitalStreamContextCharging")]
    public void ContextTypes_CanNeverBeWritten(string type)
    {
        Assert.True(WriteTiers.IsBlocked(type));
        Assert.False(WriteTiers.IsStandard(type));
    }
}
