// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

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
            Assert.Equal(PauseOutcome.Refused, await lifecycle.SetPausedAsync(moved.UserId, moved.HookId, false, CancellationToken.None));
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

        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, readerGrant)), "not_listed");
        await ListAsync(host, moved, readerGrant, hookGrant, otherReceiver);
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

        // The wrap is under the phone manifest's key epoch, which the client is given to open it.
        var wrap = Assert.Single(await CredentialFlows.WrapsAsync(host, moved.UserId, moved.ReaderId));
        Assert.Equal(moved.Change2.Manifest.KeyEpoch, wrap.KeyEpoch);
        using (ReceiverKey.Shared.Open(wrap))
        {
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.HookCredentialId, hookGrant))).StatusCode);
        var (hook, hookCredential) = await WebhookFlows.RowsAsync(host, moved.UserId, moved.HookId);
        Assert.Equal(WebhookState.Active, hook.State);
        Assert.Null(hookCredential.PausedAt);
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
