// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The history re-sync under phone keys: samples stored before the move are sealed again in place when the phone uploads
/// the same sample under its epoch (a deleted one, or one with other metadata, stays refused); the phone's signed word,
/// bound to what it saw and taken once, retires the rest without touching its delete cap; and the owner can restore
/// exactly that retirement.
/// </summary>
public sealed class PhoneHistoryTests
{
    private const int Dropped = 24;

    [PostgresFact]
    public async Task ResealRetireAndRestore_TouchExactlyTheirOwnSamples()
    {
        await using var host = IdentityHost.Start();
        var (kept, spare, gone, odd) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var dropped = Enumerable.Range(0, Dropped).Select(_ => Guid.NewGuid()).ToList();
        var moved = await MovedWithClientsAsync(host, async (userId, phone, _) =>
        {
            var (old, oldKey) = await SyntheticBatch.SealAsync(host, userId, [kept, spare, gone, odd, .. dropped]);
            using (oldKey)
            {
                await UploadTests.UploadAsync(phone, old);
            }

            (await phone.SendAsync(HttpMethod.Post, "/sync/v1/deletes", body: new { uuids = new[] { gone } })).EnsureSuccessStatusCode();
        });
        var (keyEpoch, activity) = (moved.Change2.Manifest.KeyEpoch, moved.Change2.Manifest.Groups.Single(g => g.Group == "activity"));
        var keptSeq = await SeqAsync(host, moved, kept);

        // The same samples at the same index: kept is sealed again, a new one is stored, the deleted one stays refused. Spare
        // and odd stay under the old epoch with the dropped ones.
        var (again, againKey) = SyntheticBatch.SealTo(moved.UserId, (int)keyEpoch, "activity", (int)activity.GroupEpoch, activity.PublicKey, [kept, Guid.NewGuid(), gone]);
        using (againKey)
        {
            await AssertStoredAsync(moved, again, accepted: 2, rejected: [gone], resealed: 1);
            await AssertStoredAsync(moved, again, accepted: 2, rejected: [gone], resealed: 1);
        }

        Assert.True(await SeqAsync(host, moved, kept) > keptSeq);

        // Other metadata (another start) is not the same sample: refused, the old row stays as it was.
        var (other, otherKey) = SyntheticBatch.SealTo(moved.UserId, (int)keyEpoch, "activity", (int)activity.GroupEpoch, activity.PublicKey, [odd]);
        using (otherKey)
        {
            await AssertStoredAsync(moved, other, accepted: 0, rejected: [odd]);
        }

        var group = await GroupAsync(moved.Phone);
        Assert.Equal(Dropped + 2, group.GetProperty("olderSamples").GetInt32());
        var olderType = Assert.Single(group.GetProperty("olderTypes").EnumerateArray());
        Assert.Equal(SyntheticBatch.StepType, olderType.GetProperty("type").GetString());

        // spare is the oldest left under the old epoch: index 1 of the batch made before the move.
        Assert.Equal(1_000_000, olderType.GetProperty("oldestStartUs").GetInt64());
        var highWater = group.GetProperty("highWaterSeq").GetInt64();
        var recovery = await RecoveryFlows.AddRecoveryDeviceAsync(host, moved);
        Assert.Equal(HttpStatusCode.Forbidden, (await recovery.GetAsync("/sync/v1/history")).StatusCode);

        var id = Guid.NewGuid();
        var terms = Terms(host, id, activity.GroupEpoch, keyEpoch, Dropped + 2, highWater);
        Assert.Equal(HttpStatusCode.Forbidden, await RetireAsync(recovery, moved, terms));
        Assert.Equal(HttpStatusCode.Conflict, await RetireAsync(moved.Phone, moved, terms with { GroupEpoch = activity.GroupEpoch + 1 }));
        Assert.Equal(HttpStatusCode.Conflict, await RetireAsync(moved.Phone, moved, terms with { Count = Dropped + 1 }));
        Assert.Equal(HttpStatusCode.Conflict, await RetireAsync(moved.Phone, moved, terms with { HighWaterSeq = highWater - 1 }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await RetireAsync(moved.Phone, moved, terms, signedAt: terms.AtMs + 1));
        Assert.Equal(HttpStatusCode.OK, await RetireAsync(moved.Phone, moved, terms));
        Assert.Equal(HttpStatusCode.Conflict, await RetireAsync(moved.Phone, moved, terms));
        Assert.Equal(0, (await GroupAsync(moved.Phone)).GetProperty("olderSamples").GetInt32());

        // The retirement does not count against the phone's delete cap: one more delete goes through at once.
        using (var deleted = await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/deletes", body: new { uuids = new[] { kept } }))
        {
            var result = await deleted.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((1, 0), (result.GetProperty("deleted").GetInt32(), result.GetProperty("pending").GetInt32()));
        }

        // The owner restores exactly that retirement: the retired samples, not the phone's own delete.
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        using (var restored = await browser.PostAsync($"/account/history/retirements/{id}/restore"))
        {
            Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
            Assert.Equal(Dropped + 2, (await restored.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("restored").GetInt32());
        }

        await using var context = host.Contexts.For(moved.UserId);
        Assert.Equal(Dropped + 2, await context.Samples.CountAsync(s => s.DeletedAt == null && (dropped.Contains(s.Uuid) || s.Uuid == odd || s.Uuid == spare)));
        Assert.NotNull((await context.Samples.SingleAsync(s => s.Uuid == kept)).DeletedAt);
        Assert.NotNull((await context.Samples.SingleAsync(s => s.Uuid == gone)).DeletedAt);
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.HistoryRetired));
    }

    [PostgresFact]
    public async Task ARestore_IsRefusedOnceDone_AfterAPurge_AndOutsideTheWindow_WithoutBeingRecorded()
    {
        await using var host = IdentityHost.Start();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var moved = await MovedWithClientsAsync(host, async (userId, phone, _) =>
        {
            var (old, oldKey) = await SyntheticBatch.SealAsync(host, userId, [first, second]);
            using (oldKey)
            {
                await UploadTests.UploadAsync(phone, old);
            }
        });
        var (keyEpoch, activity) = (moved.Change2.Manifest.KeyEpoch, moved.Change2.Manifest.Groups.Single(g => g.Group == "activity"));

        var done = await RetireAllAsync(host, moved, keyEpoch, activity.GroupEpoch);
        using (var browser = await IdentityFlows.SignedInAsync(host, moved.UserId))
        {
            await AssertRestoreAsync(browser, done, HttpStatusCode.OK, null);
            await AssertRestoreAsync(browser, done, HttpStatusCode.Conflict, "restored");
        }

        // A second later, so the list's newest-first order is the order of the two.
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var retired = await RetireAllAsync(host, moved, keyEpoch, activity.GroupEpoch);
        using (var browser = await IdentityFlows.SignedInAsync(host, moved.UserId))
        {
            using var listed = await browser.GetAsync("/account/history/retirements");
            var list = (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retirements").EnumerateArray().ToList();
            Assert.Equal([retired, done], list.Select(r => r.GetProperty("id").GetGuid()));
            Assert.Equal(2, list[0].GetProperty("retired").GetInt32());

            // One sample's payload is gone: nothing comes back, so no half is restored.
            await using (var context = host.Contexts.For(moved.UserId))
            {
                await context.Samples.Where(s => s.Uuid == first).ExecuteUpdateAsync(u => u.SetProperty(x => x.Ciphertext, (byte[]?)null));
            }

            await AssertRestoreAsync(browser, retired, HttpStatusCode.Conflict, "purged");
        }

        host.Clock.Advance(DeviceDeletes.UndoWindow + TimeSpan.FromSeconds(1));
        using (var late = await IdentityFlows.SignedInAsync(host, moved.UserId))
        {
            await AssertRestoreAsync(late, retired, HttpStatusCode.Conflict, "expired");
        }

        await using var after = host.Contexts.For(moved.UserId);
        Assert.Null((await after.HistoryRetirements.SingleAsync(r => r.Id == retired)).RestoredAt);
        Assert.Equal(2, await after.Samples.CountAsync(s => s.RetirementId == retired && s.DeletedAt != null));
    }

    [PostgresFact]
    public async Task AnAccountWhoseServerHoldsTheKeys_HasNoPhoneHistory()
    {
        await using var host = IdentityHost.Start();
        var (_, _, phone) = await PairedAsync(host);

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync("/sync/v1/history")).StatusCode);
    }

    // Retires every sample the group still holds under older epochs, as the phone sees them now; the retirement's id.
    private static async Task<Guid> RetireAllAsync(IdentityHost host, MovedWithClients moved, long keyEpoch, long groupEpoch)
    {
        var group = await GroupAsync(moved.Phone);
        var id = Guid.NewGuid();
        var terms = Terms(host, id, groupEpoch, keyEpoch, group.GetProperty("olderSamples").GetInt32(), group.GetProperty("highWaterSeq").GetInt64());
        Assert.Equal(HttpStatusCode.OK, await RetireAsync(moved.Phone, moved, terms));
        return id;
    }

    private static async Task AssertRestoreAsync(Browser browser, Guid id, HttpStatusCode expected, string? reason)
    {
        using var response = await browser.PostAsync($"/account/history/retirements/{id}/restore");
        Assert.Equal(expected, response.StatusCode);
        if (reason is not null)
        {
            Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        }
    }

    private static HistoryRetirementTerms Terms(IdentityHost host, Guid id, long epoch, long keyEpoch, long count, long highWater) =>
        new(id, "activity", epoch, keyEpoch, count, highWater, host.Clock.GetUtcNow().ToUnixTimeMilliseconds());

    private static async Task AssertStoredAsync(MovedWithClients moved, BatchUpload batch, int accepted, Guid[] rejected, int? resealed = null)
    {
        var stored = await UploadTests.UploadAsync(moved.Phone, batch);
        Assert.Equal(accepted, stored.GetProperty("accepted").GetInt32());
        if (resealed is { } count)
        {
            Assert.Equal(count, stored.GetProperty("resealed").GetInt32());
        }

        Assert.Equal(rejected, stored.GetProperty("rejected").EnumerateArray().Select(r => r.GetGuid()));
    }

    private static async Task<long> SeqAsync(IdentityHost host, MovedWithClients moved, Guid uuid)
    {
        await using var context = host.Contexts.For(moved.UserId);
        return (await context.Samples.SingleAsync(s => s.Uuid == uuid)).ChangeSeq;
    }

    private static async Task<JsonElement> GroupAsync(SyntheticPhone phone)
    {
        using var response = await phone.GetAsync("/sync/v1/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("groups").EnumerateArray()
            .Single(g => g.GetProperty("group").GetString() == "activity");
    }

    private static async Task<HttpStatusCode> RetireAsync(SyntheticPhone device, MovedWithClients moved, HistoryRetirementTerms terms, long? signedAt = null)
    {
        using var upload = SigningKeys.FromSeed(moved.Change2.UploadSeed);
        var signature = SigningKeys.Algorithm.Sign(upload, HistoryRetireSignature.Message(moved.UserId, terms with { AtMs = signedAt ?? terms.AtMs }));
        using var response = await device.SendAsync(HttpMethod.Post, "/sync/v1/history/retire", body: new
        {
            retirementId = terms.RetirementId, group = terms.Group, groupEpoch = terms.GroupEpoch, keyEpoch = terms.KeyEpoch,
            count = terms.Count, highWaterSeq = terms.HighWaterSeq, atMs = terms.AtMs, signature,
        });
        return response.StatusCode;
    }
}
