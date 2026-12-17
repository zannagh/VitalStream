// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>API readers and webhooks across the move to phone keys: paused, listed for the phone, re-approved by its grant.</summary>
public sealed class CredentialGrantTests
{
    [PostgresFact]
    public async Task TheMove_PausesReadersAndWebhooks_ThePhoneListsThem_AndNobodyElseResumesAHook()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);

        var (hook, hookCredential) = await WebhookFlows.RowsAsync(host, moved.UserId, moved.HookId);
        var reader = await CredentialFlows.RowAsync(host, moved.UserId, moved.ReaderId);
        Assert.Equal(WebhookState.Paused, hook.State);
        Assert.NotNull(hookCredential.PausedAt);
        Assert.NotNull(reader.PausedAt);
        using (var scope = host.Factory.Services.CreateScope())
        {
            var lifecycle = scope.ServiceProvider.GetRequiredService<WebhookLifecycle>();
            Assert.Equal(PauseOutcome.Refused, await lifecycle.SetPausedByKeyAsync(moved.UserId, moved.HookId, false, CancellationToken.None));
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<CredentialKeyring>().ReadableGroupsAsync(reader, CancellationToken.None));
        }

        using var listed = await moved.Phone.GetAsync(GrantsPath);
        var list = (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Equal(["reader", "webhook"], list.Select(e => e.GetProperty("kind").GetString()).Order(StringComparer.Ordinal));
        Assert.All(list, e => Assert.Equal(ReceiverKey.Shared.PublicBytes, e.GetProperty("publicKey").GetBytesFromBase64()));
        Assert.All(list, e => Assert.Equal(["vitals"], e.GetProperty("groups").EnumerateArray().Select(g => g.GetString())));
        Assert.Equal(WebhookFlows.Url, list.Single(e => e.GetProperty("kind").GetString() == "webhook").GetProperty("webhookUrl").GetString());
    }

    [PostgresFact]
    public async Task AReapprovalListedInAChange0_GivesTheReaderItsGroupsAtThePhonesKeyEpoch_AndLetsTheHookSendAgain()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var now = host.Clock.GetUtcNow();
        var readerGrant = Grant(moved, moved.ReaderId, now);
        var hookGrant = Grant(moved, moved.HookCredentialId, now);
        var otherReceiver = Grant(moved, moved.ReaderId, now, new ReceiverKey().PublicBytes);
        var tooLong = Grant(moved, moved.ReaderId, now, days: 200);
        using var writer = SigningKeys.FromSeed(new byte[32]);
        var writeAccess = Grant(moved, moved.ReaderId, now, writer.PublicKey.Export(KeyBlobFormat.RawPublicKey), access: "write");

        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, readerGrant)), "not_listed");
        var listed = await ListAsync(host, moved, readerGrant, hookGrant, otherReceiver, tooLong, writeAccess);
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, writeAccess)), "access");
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, tooLong)), "lifetime");
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.HookCredentialId, readerGrant)), "other_credential");
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, otherReceiver)), "other_credential");
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, readerGrant, "sleep")), "wraps");

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.ReaderId, readerGrant))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.ReaderId, readerGrant))).StatusCode);
        var reader = await CredentialFlows.RowAsync(host, moved.UserId, moved.ReaderId);
        Assert.Null(reader.PausedAt);
        using (var scope = host.Factory.Services.CreateScope())
        {
            Assert.Equal(["vitals"], await scope.ServiceProvider.GetRequiredService<CredentialKeyring>().ReadableGroupsAsync(reader, CancellationToken.None));
        }

        // The wrap opens under the phone manifest's key epoch, which sealed reads give the client.
        await using (var context = host.Contexts.For(moved.UserId))
        {
            var grant = await context.CredentialGrants.AsNoTracking().SingleAsync(g => g.CredentialId == moved.ReaderId);
            var wrap = await context.CredentialGrantWraps.AsNoTracking().SingleAsync(w => w.GrantId == grant.Id);
            Assert.Equal(moved.Change2.Manifest.KeyEpoch, grant.KeyEpoch);
            var header = new WrapHeader(moved.UserId, wrap.Id, grant.KeyEpoch);
            using var opened = ReceiverKey.Shared.Open(header, moved.ReaderId, "vitals", wrap.GroupEpoch, wrap.Enc, wrap.Ciphertext);
            Assert.Empty(await context.KeyWraps.Where(w => w.CredentialId == moved.ReaderId).ToListAsync());
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.HookCredentialId, hookGrant))).StatusCode);
        var (hook, hookCredential) = await WebhookFlows.RowsAsync(host, moved.UserId, moved.HookId);
        Assert.Equal(WebhookState.Active, hook.State);
        Assert.Null(hookCredential.PausedAt);

        // The phone lists the key's stored grant; once it drops it from its manifest, the key waits again, ended by the phone.
        using (var forPhone = await moved.Phone.GetAsync(GrantsPath))
        {
            var entry = (await forPhone.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == moved.ReaderId);
            Assert.Equal(readerGrant, entry.GetProperty("grant").GetBytesFromBase64());
        }

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await ListAfterAsync(host, moved, moved.Change2.Manifest.Counter + 2, listed, hookGrant);
        Assert.Equal(CredentialPause.EndedByPhone, (await CredentialFlows.RowAsync(host, moved.UserId, moved.ReaderId)).PauseReason);
        Assert.Null((await CredentialFlows.RowAsync(host, moved.UserId, moved.HookCredentialId)).PausedAt);
    }

    [PostgresFact]
    public async Task APhoneKeyChange_PausesEveryReapprovedKeyAndHookAgain_ForTheOwnerAndThePhoneToSee()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var now = host.Clock.GetUtcNow();
        var readerGrant = Grant(moved, moved.ReaderId, now);
        var hookGrant = Grant(moved, moved.HookCredentialId, now);
        var listed = await ListAsync(host, moved, readerGrant, hookGrant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.ReaderId, readerGrant))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.HookCredentialId, hookGrant))).StatusCode);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, await RotateAsync(host, moved, moved.Change2.Manifest.Counter + 2, listed));

        var reader = await CredentialFlows.RowAsync(host, moved.UserId, moved.ReaderId);
        var (hook, hookCredential) = await WebhookFlows.RowsAsync(host, moved.UserId, moved.HookId);
        Assert.Equal(CredentialPause.KeyChange, reader.PauseReason);
        Assert.Equal(CredentialPause.KeyChange, hookCredential.PauseReason);
        Assert.Equal(WebhookState.Paused, hook.State);
        using (var scope = host.Factory.Services.CreateScope())
        {
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<CredentialKeyring>().ReadableGroupsAsync(reader, CancellationToken.None));
        }

        using var forPhone = await moved.Phone.GetAsync(GrantsPath);
        var list = (await forPhone.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.All(list, e => Assert.Equal("key-change", e.GetProperty("pausedFor").GetString()));
        var credentials = await CredentialFlows.ListedAsync(moved.Browser);
        Assert.Equal("key-change", credentials.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == moved.ReaderId).GetProperty("pausedFor").GetString());
        var hooks = await WebhookFlows.ListedAsync(moved.Browser);
        Assert.Equal("key-change", hooks.EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == moved.HookId).GetProperty("pausedFor").GetString());
    }

    [PostgresFact]
    public async Task AHookLeftPausedMoreThanAWeek_IsStoppedWithANotice_AndCannotBeReapproved()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);

        host.Clock.Advance(TimeSpan.FromDays(6));
        await PhoneMovePause.StopOverdueAsync(host.Contexts, host.Clock.GetUtcNow(), CancellationToken.None);
        Assert.Equal(WebhookState.Paused, (await WebhookFlows.RowsAsync(host, moved.UserId, moved.HookId)).Webhook.State);

        host.Clock.Advance(TimeSpan.FromDays(2));
        await PhoneMovePause.StopOverdueAsync(host.Contexts, host.Clock.GetUtcNow(), CancellationToken.None);
        Assert.Equal(WebhookState.Stopped, (await WebhookFlows.RowsAsync(host, moved.UserId, moved.HookId)).Webhook.State);
        await using (var context = host.Contexts.For(moved.UserId))
        {
            Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.WebhookStopped && n.CredentialId == moved.HookCredentialId));
        }

        var grant = Grant(moved, moved.HookCredentialId, host.Clock.GetUtcNow());
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.HookCredentialId, grant)), "stopped");
    }
}
