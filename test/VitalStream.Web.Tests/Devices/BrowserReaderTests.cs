// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Browser readers: the browser's request, the phone's grant, the lists and the stop from the web (docs/web-reading.md).</summary>
[Trait("Db", "Postgres")]
public sealed class BrowserReaderTests
{
    [PostgresFact]
    public async Task Request_GrantedByThePhone_IsListed_ThenStoppedFromTheWeb()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await WithBrowserAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var approval = await RequestAsync(browser);
        Assert.Equal("pending", await StateAsync(browser, approval.RequestId));

        var grant = Grant(userId, approval, now);
        var signed = chain.SignGrant(grant);
        var genesis = chain.Genesis(now);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, genesis, chain.Next(genesis, 2, now + 1000, signed))).StatusCode);
        var upload = Upload(approval, signed, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostGrantAsync(phone, upload)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostGrantAsync(phone, upload)).StatusCode);

        var status = await (await browser.GetAsync($"{Requests}/{approval.RequestId}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("granted", status.GetProperty("state").GetString());
        Assert.Equal(grant.GrantId, status.GetProperty("grantId").GetGuid());
        var listed = Assert.Single((await (await browser.GetAsync(Readers)).Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(["activity", "sleep"], listed.GetProperty("groups").EnumerateArray().Select(g => g.GetString()));
        Assert.Equal(2, await CountAsync(host, userId, c => c.BrowserGrantWraps));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync($"{Readers}/{grant.GrantId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync($"{Readers}/{grant.GrantId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.DeleteAsync($"{Readers}/{Guid.NewGuid()}")).StatusCode);

        Assert.Equal(0, await CountAsync(host, userId, c => c.BrowserGrantWraps));
        var replayed = await PostGrantAsync(phone, upload);
        Assert.Equal(HttpStatusCode.Conflict, replayed.StatusCode);
        Assert.Equal("stopped", await ReasonAsync(replayed));
        var seen = Assert.Single((await (await phone.GetAsync(PhoneGrants)).Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, seen.GetProperty("stoppedAt").ValueKind);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.BrowserReaderAdded));
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.BrowserReaderStopped));
    }

    [PostgresFact]
    public async Task Grants_ThatDoNotAnswerTheRequestOrTheManifest_AreRefused_AndNothingIsStored()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await WithBrowserAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var approval = await RequestAsync(browser);
        var grant = Grant(userId, approval, now);
        var signed = chain.SignGrant(grant);
        var unlisted = Grant(userId, approval, now);
        var otherKey = Grant(userId, approval with { PublicKey = (await RequestAsync(browser)).PublicKey }, now);
        var unknownGroup = Grant(userId, approval, now, "activity", "body");
        var genesis = chain.Genesis(now);
        var listing = chain.Next(genesis, 2, now + 1000, signed, chain.SignGrant(otherKey), chain.SignGrant(unknownGroup));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, genesis, listing)).StatusCode);

        var cases = new (object Upload, string Reason)[]
        {
            (Upload(approval, signed, grant, secret: RandomNumberGenerator.GetBytes(16)), "unknown_request"),
            (Upload(approval, chain.SignGrant(unlisted), unlisted), "not_listed"),
            (Upload(approval, chain.SignGrant(otherKey), otherKey), "other_request"),
            (Upload(approval, chain.SignGrant(unknownGroup), unknownGroup), "group_epoch"),
            (Upload(approval, signed, unknownGroup), "wraps"),
            (Upload(approval, signed[..^1], grant), "malformed"),
        };
        foreach (var (upload, reason) in cases)
        {
            var response = await PostGrantAsync(phone, upload);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(reason, await ReasonAsync(response));
        }

        Assert.Equal(0, await CountAsync(host, userId, c => c.BrowserGrants));
        Assert.Equal("pending", await StateAsync(browser, approval.RequestId));
        Assert.Equal(HttpStatusCode.BadRequest, (await PostGrantAsync(phone, new { requestId = approval.RequestId })).StatusCode);
    }

    [PostgresFact]
    public async Task PhoneThatMustBeConfirmedAfterAReset_CannotPostAGrant()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await WithBrowserAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var approval = await RequestAsync(browser);
        var grant = Grant(userId, approval, now);
        var signed = chain.SignGrant(grant);
        var genesis = chain.Genesis(now);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, genesis, chain.Next(genesis, 2, now + 1000, signed))).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await PostGrantAsync(phone, Upload(approval, signed, grant))).StatusCode);
        Assert.Equal(0, await CountAsync(host, userId, c => c.BrowserGrants));
    }

    [PostgresFact]
    public async Task ServerKeyAccount_GetsNotFoundEverywhere_AndNothingChanges()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        using var key = NSec.Cryptography.Key.Create(NSec.Cryptography.KeyAgreementAlgorithm.X25519);
        var publicKey = key.PublicKey.Export(NSec.Cryptography.KeyBlobFormat.RawPublicKey);

        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync(browser, publicKey, RandomNumberGenerator.GetBytes(16))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(Readers)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.DeleteAsync($"{Readers}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"{Requests}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(PhoneGrants)).StatusCode);
        Assert.Equal(0, await CountAsync(host, userId, c => c.BrowserReaderRequests));
    }

    [PostgresFact]
    public async Task Requests_AreLimited_AndNeedAnAcceptableKey()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await WithBrowserAsync(host);
        for (var i = 0; i < 5; i++)
        {
            await RequestAsync(browser);
        }

        using var key = NSec.Cryptography.Key.Create(NSec.Cryptography.KeyAgreementAlgorithm.X25519);
        var publicKey = key.PublicKey.Export(NSec.Cryptography.KeyBlobFormat.RawPublicKey);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await AskAsync(browser, publicKey, RandomNumberGenerator.GetBytes(16))).StatusCode);

        host.Clock.Advance(TimeSpan.FromMinutes(16));
        var smallOrder = new byte[32];
        smallOrder[0] = 1;
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(browser, smallOrder, RandomNumberGenerator.GetBytes(16))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(browser, publicKey, RandomNumberGenerator.GetBytes(16), new byte[31])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync(Requests, new { publicKey, secretHash = new byte[32] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(browser, publicKey, RandomNumberGenerator.GetBytes(16))).StatusCode);
    }

    private static async Task<string?> StateAsync(Browser browser, Guid requestId) =>
        (await (await browser.GetAsync($"{Requests}/{requestId}")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString();

    private static async Task<int> CountAsync<T>(IdentityHost host, Guid userId, Func<Core.Data.VitalStreamDbContext, IQueryable<T>> rows)
    {
        await using var context = host.Contexts.For(userId);
        return await rows(context).CountAsync();
    }
}
