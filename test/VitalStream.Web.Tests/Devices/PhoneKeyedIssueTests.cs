// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Readers and webhooks made on the web for a phone-keyed account: made with no keys after a fresh passkey sign-in,
/// paused as new, listed for the phone, and reading only after the phone's grant. Write clients are refused.
/// </summary>
public sealed class PhoneKeyedIssueTests
{
    [PostgresFact]
    public async Task AReaderMadeOnTheWeb_WaitsForThePhone_AndReadsAfterItsGrant()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);

        using var made = await CredentialFlows.CreateAsync(browser, CredentialFlows.Body(read: ["vitals"]));
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        var created = await made.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(created.GetProperty("awaitsPhone").GetBoolean());
        var readerId = created.GetProperty("id").GetGuid();
        var row = await CredentialFlows.RowAsync(host, moved.UserId, readerId);
        Assert.Equal(CredentialPause.New, row.PauseReason);
        Assert.NotNull(row.PausedAt);
        using (var scope = host.Factory.Services.CreateScope())
        {
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<CredentialKeyring>().ReadableGroupsAsync(row, CancellationToken.None));
        }

        using (var listed = await moved.Phone.GetAsync(GrantsPath))
        {
            var entry = (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == readerId);
            Assert.Equal("new", entry.GetProperty("pausedFor").GetString());
        }

        var grant = Grant(moved, readerId, host.Clock.GetUtcNow());
        await ListAsync(host, moved, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, readerId, grant))).StatusCode);
        var approved = await CredentialFlows.RowAsync(host, moved.UserId, readerId);
        Assert.Null(approved.PausedAt);
        using var after = host.Factory.Services.CreateScope();
        Assert.Equal(["vitals"], await after.ServiceProvider.GetRequiredService<CredentialKeyring>().ReadableGroupsAsync(approved, CancellationToken.None));
    }

    [PostgresFact]
    public async Task AWebhookMadeOnTheWeb_IsPausedUntilThePhoneApproves_AWriteClientIsRefused_AndAnOldSignInIsNotEnough()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);

        using (var made = await browser.PostAsync("/account/webhooks", WebhookFlows.Body("vitals")))
        {
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
            var created = await made.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(created.GetProperty("awaitsPhone").GetBoolean());
            var (hook, credential) = await WebhookFlows.RowsAsync(host, moved.UserId, created.GetProperty("id").GetGuid());
            Assert.Equal(WebhookState.Paused, hook.State);
            Assert.Equal(CredentialPause.New, credential.PauseReason);
        }

        using (var writer = await CredentialFlows.CreateAsync(browser, CredentialFlows.Body(read: ["sleep"], writes: ["vitals"])))
        {
            Assert.Equal(HttpStatusCode.Conflict, writer.StatusCode);
            Assert.Equal("phone_keys", (await writer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        }

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        using var stale = await CredentialFlows.CreateAsync(browser, CredentialFlows.Body(read: ["vitals"]));
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
    }
}
