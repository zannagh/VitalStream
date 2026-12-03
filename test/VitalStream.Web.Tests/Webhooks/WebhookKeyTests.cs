// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A webhook's key material: exactly its groups, no API access, and the same stops as an API credential.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookKeyTests
{
    [PostgresFact]
    public async Task TheReceiversKey_OpensExactlyTheChosenGroups_AndNobodyElseDoes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);

        var (id, _) = await CreatedAsync(browser, "sleep", "vitals");

        Assert.Equal([TypeGroup.Vitals, TypeGroup.Sleep], (await OpenedAsync(host, userId, id)).Select(o => o.Group).Order());
        Assert.True(await MayDeliverAsync(host, userId, id));
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => OpenedAsync(host, userId, id, new ReceiverKey()));

        // The server keeps nothing that opens the wraps: no access key, sealed or wrapped.
        var (_, credential) = await RowsAsync(host, userId, id);
        Assert.Null(credential.SealedAccessKey);
        Assert.Null(credential.AccessWrapCiphertext);
    }

    [PostgresFact]
    public async Task EveryGroupOfTheCatalogue_CanBeChosen()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var all = Enum.GetValues<TypeGroup>();

        var (id, _) = await CreatedAsync(browser, [.. all.Select(Core.Data.TypeGroupNames.NameOf)]);

        Assert.Equal(all, (await OpenedAsync(host, userId, id)).Select(o => o.Group).Order());
    }

    [PostgresFact]
    public async Task TheSecret_NeverAuthenticatesAnApiRequest_AndTheHookIsNoApiCredential()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser);
        var asApi = ApiCredentialToken.Prefix + secret[WebhookToken.Prefix.Length..];

        Assert.Equal(CredentialAuthOutcome.Refused, await CredentialFlows.AuthenticateAsync(host, asApi));
        Assert.Empty((await CredentialFlows.ListedAsync(browser)).EnumerateArray());

        // Not even with a verifier that matches and a genuine tag: hook scopes alone refuse it.
        var (_, credential) = await RowsAsync(host, userId, id);
        credential.Verifier = CredentialWraps.ComputeVerifier(SecretBytes(secret), credential.Id);
        var mac = Service<CredentialIntegrity>(host).Tag(credential);
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.ExecuteUpdateAsync(u => u.SetProperty(c => c.Verifier, credential.Verifier).SetProperty(c => c.RowMac, mac));
        }

        Assert.Equal(CredentialAuthOutcome.Refused, await CredentialFlows.AuthenticateAsync(host, asApi));
    }

    [PostgresFact]
    public async Task AnApiCredentialRequest_CannotAskForHookScopes()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);

        var refused = await CredentialFlows.CreateAsync(browser, CredentialFlows.Body(read: ["hook:vitals"]));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [PostgresFact]
    public async Task Creating_NeedsARecentPassphrase_AndValidInput()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        foreach (var body in new object[]
        {
            Body(), Body("unknown"), new { name = "x", url = "http://hooks.example.test/", publicKey = ReceiverKey.PublicText, groups = new[] { "vitals" } },
            new { name = "\u202e", url = Url, publicKey = ReceiverKey.PublicText, groups = new[] { "vitals" } },
            new { name = "x", url = Url, groups = new[] { "vitals" } },
            new { name = "x", url = Url, publicKey = "not a key", groups = new[] { "vitals" } },
            new { name = "x", url = Url, publicKey = Convert.ToBase64String(new byte[32]), groups = new[] { "vitals" } },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/webhooks", body)).StatusCode);
        }

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/webhooks", Body("vitals"))).StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Empty(await context.Webhooks.ToListAsync());
    }

    [PostgresFact]
    public async Task AnAccount_HasAtMostTenWebhooks_AndNeverSeesAnothers()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var last = Guid.Empty;
        for (var i = 0; i < WebhookPolicy.MaxPerAccount; i++)
        {
            (last, _) = await CreatedAsync(browser);
        }

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await browser.PostAsync("/account/webhooks", Body("vitals"))).StatusCode);

        using var stranger = await IdentityFlows.SignedInAsync(host, (await StrangerAsync(host)).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/account/webhooks/{last}/pause", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(stranger, last)).StatusCode);
        Assert.Empty((await ListedAsync(stranger)).EnumerateArray());
    }

    [PostgresFact]
    public async Task ANewSecret_KeepsTheHook_AndRetiresTheOldKeys()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, old) = await CreatedAsync(browser, "sleep");

        var (same, secret) = await RotatedAsync(browser, id);

        Assert.Equal(id, same);
        Assert.NotEqual(old, secret);
        Assert.Equal([TypeGroup.Sleep], (await OpenedAsync(host, userId, id)).Select(o => o.Group));
        await using var context = host.Contexts.For(userId);
        var retired = await context.ApiCredentials.AsNoTracking().SingleAsync(c => c.Id == CredentialId(old));
        Assert.NotNull(retired.RevokedAt);
        Assert.Null(retired.SealedAccessKey);
        Assert.Empty(await context.KeyWraps.Where(w => w.CredentialId == retired.Id).ToListAsync());
    }

    [PostgresFact]
    public async Task AGroupRotation_GivesTheHookTheNewKey_UnlessItWasDeletedAsLeaked()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (kept, _) = await CreatedAsync(browser, "sleep");
        var (leaked, leakedSecret) = await CreatedAsync(browser, "sleep");

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, leaked, "leaked")).StatusCode);

        Assert.Equal([1, 2], (await OpenedAsync(host, userId, kept)).Select(o => o.Epoch).Order());
        await using var context = host.Contexts.For(userId);
        Assert.Empty(await context.KeyWraps.Where(w => w.CredentialId == CredentialId(leakedSecret)).ToListAsync());
        Assert.False(await context.Webhooks.AnyAsync(h => h.Id == leaked));
    }

    [PostgresFact]
    public async Task AFullRotation_StopsTheHook_AndANewSecretStartsItAgain()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep", "vitals");
        var code = await KeyRotationTests.StartAsync(browser, "/account/keys/rotate", new { passphrase = KeyLifecycleTests.NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = AccountSetupFlows.LastGroup(code) })).StatusCode);

        Assert.False(await MayDeliverAsync(host, userId, id));
        Assert.Equal("stopped", await StateAsync(browser, id));
        Assert.Empty(await CredentialFlows.WrapsAsync(host, userId, (await RowsAsync(host, userId, id)).Credential.Id));
        (await UnlockTests.UnlockAsync(browser, KeyLifecycleTests.NewPassphrase)).EnsureSuccessStatusCode();
        await RotatedAsync(browser, id);

        Assert.True(await MayDeliverAsync(host, userId, id));
        Assert.Equal([TypeGroup.Vitals, TypeGroup.Sleep], (await OpenedAsync(host, userId, id)).Select(o => o.Group).Distinct().Order());
        await using var context = host.Contexts.For(userId);
        Assert.Contains(NoticeKind.WebhookStopped, await context.Notices.Select(n => n.Kind).ToListAsync());
    }

    [PostgresFact]
    public async Task ANewReceiverKey_ReplacesTheOldOne()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var next = new ReceiverKey();

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { publicKey = "not a key" })).StatusCode);
        (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { publicKey = next.Text })).EnsureSuccessStatusCode();

        Assert.Equal([TypeGroup.Sleep], (await OpenedAsync(host, userId, id, next)).Select(o => o.Group));
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => OpenedAsync(host, userId, id));
    }

    [PostgresFact]
    public async Task LocationAndDeviceData_NeedTheOwnersConfirmation()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        foreach (var group in new[] { "location", "device" })
        {
            object Asking(string[]? confirmedGroups) =>
                new { name = "x", url = Url, publicKey = ReceiverKey.PublicText, groups = new[] { "sleep", group }, confirmedGroups };

            Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/webhooks", Asking(null))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/webhooks", Asking(["sleep"]))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/account/webhooks", Asking([group]))).StatusCode);
        }
    }

    private static T Service<T>(IdentityHost host)
        where T : notnull => (T)host.Factory.Services.GetService(typeof(T))!;

    private static async Task<User> StrangerAsync(IdentityHost host)
    {
        var id = Guid.NewGuid();
        var user = new User { Id = id, Name = "synthetic stranger", CreatedAt = host.Clock.GetUtcNow() };
        await using var context = host.Contexts.For(id);
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
    }
}
