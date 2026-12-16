// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Context;

[Trait("Db", "Postgres")]
public sealed class ContextDataTests
{
    private const string LocationType = "VitalStreamContextLocation";

    [PostgresFact]
    public async Task ARecordSentAgainUnderAnotherLocationType_IsListedAsRejected_AndTheRestOfTheBatchIsStored()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await ContextOnAsync(host);
        var known = Guid.NewGuid();
        var (first, firstKey) = await SyntheticBatch.SealAsync(host, userId, [known], group: "location", type: LocationType);
        using var owned = firstKey;
        Assert.Equal(1, (await UploadAsync(phone, first)).GetProperty("accepted").GetInt32());
        var (again, againKey) = await SyntheticBatch.SealAsync(
            host, userId, [known, Guid.NewGuid()], group: "location", type: "VitalStreamContextVisit");
        using var alsoOwned = againKey;

        var answer = await UploadAsync(phone, again);

        Assert.Equal(1, answer.GetProperty("accepted").GetInt32());
        Assert.Equal(known, Assert.Single(answer.GetProperty("rejected").EnumerateArray()).GetGuid());
        await using var context = host.Contexts.For(userId);
        Assert.Equal(LocationType, (await context.Samples.SingleAsync(s => s.Uuid == known)).Type);
        Assert.Equal(2, await context.Samples.CountAsync());
    }

    [PostgresFact]
    public async Task Deleting_MarksEveryContextSampleDeletedPastTheUndoWindow_AndLeavesHealthSamples()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await ContextOnAsync(host);
        var (health, healthKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        var (place, placeKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid(), Guid.NewGuid()], group: "location", type: LocationType);
        var (event1, eventKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "device", type: "VitalStreamContextWifi");
        using var k1 = healthKey;
        using var k2 = placeKey;
        using var k3 = eventKey;
        foreach (var batch in new[] { health, place, event1 })
        {
            Assert.Equal(batch.Samples.Count, (await UploadAsync(phone, batch)).GetProperty("accepted").GetInt32());
        }

        using var scope = host.Factory.Services.CreateScope();
        var deleted = await scope.ServiceProvider.GetRequiredService<ContextData>().DeleteStoredAsync(userId, CancellationToken.None);

        Assert.Equal(3, deleted);
        await using var context = host.Contexts.For(userId);
        var rows = await context.Samples.AsNoTracking().ToListAsync();
        Assert.Equal(3, rows.Count(s => s.DeletedAt is not null));
        Assert.All(rows.Where(s => s.DeletedAt is not null), s => Assert.True(s.DeletedAt <= host.Clock.GetUtcNow() - TimeSpan.FromDays(7)));
        Assert.Single(rows, s => s.DeletedAt is null);
    }

    [Fact]
    public void ADeletionsTombstoneOutlivesThePhonesSendWindow()
    {
        // FileContextEventLog.retention on the phone is 21 days.
        Assert.True(DeletedSamplePurge.TombstoneLifetime - DeviceDeletes.UndoWindow > TimeSpan.FromDays(21));
    }

    [PostgresFact]
    public async Task AKeyForLocationOrDeviceNeedsTheConfirmationOnTheJsonRouteToo()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);

        foreach (var group in new[] { "location", "device" })
        {
            var refused = await browser.PostAsync("/account/credentials", new { name = "Synthetic", readGroups = new[] { group }, readsOwnWrites = false, publicKey = Webhooks.ReceiverKey.PublicText });
            var confirmed = await browser.PostAsync(
                "/account/credentials",
                new { name = "Synthetic", readGroups = new[] { group }, readsOwnWrites = false, publicKey = Webhooks.ReceiverKey.PublicText, confirmedReadGroups = new[] { group } });

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        }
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

    // An account made by phone setup whose phone then turns context data on: its next manifest lists the location and
    // device groups beside the health groups, at the same key epoch.
    private static async Task<(Guid UserId, SyntheticPhone Phone)> ContextOnAsync(IdentityHost host)
    {
        var (userId, _, phone, genesis) = await PhoneSetupFlows.ReadyAsync(host);
        var manifest = genesis.Manifest;
        var added = ContextData.Groups.Select(g => new ManifestGroupKey(g, 1, PublicOf(NewX25519Private())));
        var next = manifest with
        {
            Counter = manifest.Counter + 1, SignedAtMs = host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), PreviousHash = SHA256.HashData(genesis.Signed),
            Change = KeyChange.None, Groups = [.. manifest.Groups.Concat(added).OrderBy(g => g.Group, StringComparer.Ordinal)],
        };
        using var identity = SigningKeys.FromSeed(genesis.IdentitySeed);
        using var sent = await phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest", body: new { manifests = new[] { PhoneManifestSigner.Sign(next, identity) } });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        return (userId, phone);
    }
}
