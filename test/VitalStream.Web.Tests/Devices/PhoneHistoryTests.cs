// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The history re-sync under phone keys: samples stored before the move are sealed again in place when the phone uploads
/// them under its epoch, the phone sees what is left, and its signed word retires the rest (deleted, undoable, announced).
/// </summary>
public sealed class PhoneHistoryTests
{
    [PostgresFact]
    public async Task OldSamplesAreSealedAgainInPlace_AndTheRestIsRetiredOnThePhonesSignedWord()
    {
        await using var host = IdentityHost.Start();
        var (kept, dropped) = (Guid.NewGuid(), Guid.NewGuid());
        var moved = await MovedWithClientsAsync(host, async (userId, phone, _) =>
        {
            var (old, oldKey) = await SyntheticBatch.SealAsync(host, userId, [kept, dropped]);
            using (oldKey)
            {
                await UploadTests.UploadAsync(phone, old);
            }
        });
        var manifest = moved.Change2.Manifest;
        var activity = manifest.Groups.Single(g => g.Group == "activity");
        Assert.Equal(2, await OlderAsync(moved));

        var (again, againKey) = SyntheticBatch.SealTo(moved.UserId, (int)manifest.KeyEpoch, "activity", (int)activity.GroupEpoch, activity.PublicKey, [kept]);
        using (againKey)
        {
            var stored = await UploadTests.UploadAsync(moved.Phone, again);
            Assert.Equal(1, stored.GetProperty("accepted").GetInt32());
            Assert.Empty(stored.GetProperty("rejected").EnumerateArray());
        }

        Assert.Equal(1, await OlderAsync(moved));
        var recovery = await RecoveryFlows.AddRecoveryDeviceAsync(host, moved);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        Assert.Equal(HttpStatusCode.Forbidden, await RetireAsync(recovery, moved, activity.GroupEpoch, now));
        Assert.Equal(HttpStatusCode.Conflict, await RetireAsync(moved.Phone, moved, activity.GroupEpoch + 1, now));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await RetireAsync(moved.Phone, moved, activity.GroupEpoch, now, signedAt: now + 1));
        Assert.Equal(HttpStatusCode.OK, await RetireAsync(moved.Phone, moved, activity.GroupEpoch, now));

        Assert.Equal(0, await OlderAsync(moved));
        await using var context = host.Contexts.For(moved.UserId);
        Assert.NotNull((await context.Samples.SingleAsync(s => s.Uuid == dropped)).DeletedAt);
        Assert.Null((await context.Samples.SingleAsync(s => s.Uuid == kept)).DeletedAt);
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.HistoryRetired));
    }

    private static async Task<int> OlderAsync(MovedWithClients moved)
    {
        using var response = await moved.Phone.GetAsync("/sync/v1/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var groups = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("groups").EnumerateArray();
        return groups.Single(g => g.GetProperty("group").GetString() == "activity").GetProperty("olderSamples").GetInt32();
    }

    private static async Task<HttpStatusCode> RetireAsync(SyntheticPhone device, MovedWithClients moved, long epoch, long atMs, long? signedAt = null)
    {
        using var upload = SigningKeys.FromSeed(moved.Change2.UploadSeed);
        var signature = SigningKeys.Algorithm.Sign(upload, HistoryRetireSignature.Message(moved.UserId, "activity", epoch, signedAt ?? atMs));
        using var response = await device.SendAsync(
            HttpMethod.Post, "/sync/v1/history/retire", body: new { group = "activity", groupEpoch = epoch, atMs, signature });
        return response.StatusCode;
    }
}
