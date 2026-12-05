// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Context;

[Trait("Db", "Postgres")]
public sealed class ContextDataTests
{
    private const string LocationType = "VitalStreamContextLocation";

    [PostgresTheory]
    [InlineData(LocationType)]
    [InlineData("VitalStreamContextVisit")]
    [InlineData("VitalStreamContextTrack")]
    [InlineData("VitalStreamContextWorkout")]
    public async Task ANewAccount_RefusesContextUploads_UntilTheOwnerTurnsThemOn_AndAgainAfterTurningThemOff(string type)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "location", type: type);
        using var owned = dataKey;

        Assert.Equal(HttpStatusCode.Locked, (await PostAsync(phone, batch)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/enable")).StatusCode);
        Assert.Equal(1, (await UploadAsync(phone, batch)).GetProperty("accepted").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/disable")).StatusCode);
        var (second, secondKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "location", type: type);
        using var alsoOwned = secondKey;

        Assert.Equal(HttpStatusCode.Locked, (await PostAsync(phone, second)).StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Samples.CountAsync());
    }

    [PostgresFact]
    public async Task ARecordSentAgainUnderAnotherLocationType_IsListedAsRejected_AndTheRestOfTheBatchIsStored()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/enable")).StatusCode);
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

    [PostgresFact]
    public async Task TheSignedManifestIsTheSwitch_ListedOnlyWhileOn_AndADatabaseWriterCannotTurnItOn()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "location", type: LocationType);
        using var owned = dataKey;
        async Task<string[]> ListedAsync()
        {
            await using var read = host.Contexts.For(userId);
            return [.. ManifestRows.Stored(await read.Users.AsNoTracking().SingleAsync())!.Groups.Select(g => g.Group)];
        }

        Assert.DoesNotContain("location", await ListedAsync());
        await using (var writer = host.Contexts.For(userId))
        {
            // A database writer sets the flag without the owner: the signed manifest still lacks the group, so the switch
            // reads as off and nothing is stored.
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ContextDataEnabled, true));
        }

        Assert.Equal(HttpStatusCode.Locked, (await PostAsync(phone, batch)).StatusCode);
        await using (var writer = host.Contexts.For(userId))
        {
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ContextDataEnabled, false));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/enable")).StatusCode);
        Assert.Contains("location", await ListedAsync());
        Assert.Contains("device", await ListedAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/disable")).StatusCode);
        Assert.DoesNotContain("location", await ListedAsync());
    }

    [PostgresFact]
    public async Task ADatabaseFlag_IsNeverSignedInByLaterKeyChanges()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PairedAsync(host);
        await using (var writer = host.Contexts.For(userId))
        {
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ContextDataEnabled, true));
        }

        // The owner's next single-group rotation publishes a manifest: it still lacks the context groups.
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        await using var read = host.Contexts.For(userId);
        var user = await read.Users.AsNoTracking().SingleAsync();
        var groups = ManifestRows.Stored(user)!.Groups.Select(g => g.Group).ToList();
        Assert.DoesNotContain("location", groups);
        Assert.DoesNotContain("device", groups);
        var keys = await read.GroupKeys.AsNoTracking().ToListAsync();

        // The same holds for any other path through the builder (the queue-key refresh uses it).
        var built = ManifestRows.Build(user, user.ManifestCounter + 1, new byte[32], keys, ManifestRows.Stored(user));
        Assert.DoesNotContain(built.Groups, g => g.Group is "location" or "device");
    }

    [PostgresFact]
    public async Task ATamperedStoredManifest_StopsTheNextRotation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PairedAsync(host);
        async Task<byte[]> StoredAsync()
        {
            await using var read = host.Contexts.For(userId);
            return (await read.Users.AsNoTracking().SingleAsync()).Manifest!;
        }

        async Task PlantAsync(byte[] manifest)
        {
            await using var writer = host.Contexts.For(userId);
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, manifest));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/enable")).StatusCode);
        var whileOn = await StoredAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/disable")).StatusCode);
        var whileOff = await StoredAsync();
        var forged = whileOff.ToArray();
        forged[^1] ^= 1;

        // An older genuine manifest that lists location, then one with a broken signature.
        foreach (var planted in new[] { whileOn, forged })
        {
            await PlantAsync(planted);

            Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);
            Assert.Equal(planted, await StoredAsync());
        }

        await PlantAsync(whileOff);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);
    }

    [Fact]
    public void ADeletionsTombstoneOutlivesThePhonesSendWindow()
    {
        // FileContextEventLog.retention on the phone is 21 days.
        Assert.True(DeletedSamplePurge.TombstoneLifetime - DeviceDeletes.UndoWindow > TimeSpan.FromDays(21));
    }

    [PostgresFact]
    public async Task APageBoundaryInsideOneTime_NeverSkipsOrRepeatsARow()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var uuids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();

        // Five samples at the same time: only the uuid tells them apart.
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids, span: (60_000_000, 60_000_000));
        using var owned = dataKey;
        await UploadAsync(phone, batch);
        await using var context = host.Contexts.For(userId);
        var all = await SampleBrowser.Rows(context, userId, new SampleQuery(SyntheticBatch.StepType)).ToListAsync();
        var seen = new List<Guid>();

        var cursor = (Us: 0L, Uuid: (Guid?)null);
        while (true)
        {
            var page = (await SampleBrowser.Rows(context, userId, new SampleQuery(SyntheticBatch.StepType, AfterUs: cursor.Us, AfterUuid: cursor.Uuid)).ToListAsync()).Take(2).ToList();
            if (page.Count == 0)
            {
                break;
            }

            seen.AddRange(page.Select(r => r.Uuid));
            cursor = (page[^1].StartUs, page[^1].Uuid);
        }

        Assert.Equal(all.Select(r => r.Uuid), seen);
        Assert.Equal(5, seen.Distinct().Count());
    }

    [PostgresFact]
    public async Task AnAccountWithoutTheContextKeys_GetsThemWhenTheOwnerTurnsItOn()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await PairedWithPassphraseAsync(host);
        await using (var old = host.Contexts.For(userId))
        {
            // As an account made before context data: no keys for the two groups.
            await old.GroupKeys.Where(g => g.Group == Core.Entities.TypeGroup.Location || g.Group == Core.Entities.TypeGroup.Device).ExecuteDeleteAsync();
        }

        // Unlocked afresh: such an account's session never held keys for the two groups.
        (await UnlockTests.UnlockAsync(browser, passphrase)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/context/enable")).StatusCode);

        await using var read = host.Contexts.For(userId);
        var groups = ManifestRows.Stored(await read.Users.AsNoTracking().SingleAsync())!.Groups.Select(g => g.Group).ToList();
        Assert.Contains("location", groups);
        Assert.Contains("device", groups);
        Assert.Equal(2, await read.GroupKeys.CountAsync(g => g.Group == Core.Entities.TypeGroup.Location || g.Group == Core.Entities.TypeGroup.Device));
    }

    [PostgresFact]
    public async Task AKeyForLocationOrDeviceNeedsTheConfirmationOnTheJsonRouteToo()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);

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
}
