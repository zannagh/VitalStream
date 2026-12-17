// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Writes;
using static VitalStream.Web.Tests.Devices.UploadTests;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// An account made by phone setup whose row carries a server manifest (written into the database, say) does not read as
/// phone-keyed, and nothing else checks uploads or writes any more: it takes no upload (503) and no write (403), its
/// context switch reads unvouched, and it has no browser readers (404, nothing stored).
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerManifestLeftoverTests
{
    [PostgresFact]
    public async Task AccountCarryingAServerManifest_TakesNoUploadOrWrite_AndItsContextSwitchIsUnvouched()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var (before, beforeKey) = await SyntheticBatch.SealAsync(host, flows.UserId, [Guid.NewGuid()]);
        using var ownedBefore = beforeKey;
        Assert.Equal(1, (await UploadAsync(flows.Phone, before)).GetProperty("accepted").GetInt32());
        var (after, afterKey) = await SyntheticBatch.SealAsync(host, flows.UserId, [Guid.NewGuid()]);
        using var ownedAfter = afterKey;
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, RandomNumberGenerator.GetBytes(64)));
        }

        using var upload = await PostAsync(flows.Phone, after);
        using var write = await WriteFlows.PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, upload.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        await using var check = host.Contexts.For(flows.UserId);
        Assert.Equal(1, await check.Samples.CountAsync());
        Assert.Equal(0, await check.WriteQueue.CountAsync());
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.Equal(ContextSwitchState.Unvouched, await ContextSwitch.ReadAsync(check, anchors, flows.UserId, CancellationToken.None));
    }

    [PostgresFact]
    public async Task AccountCarryingAServerManifest_HasNoBrowserReaders()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, RandomNumberGenerator.GetBytes(64)));
        }

        using var key = NSec.Cryptography.Key.Create(NSec.Cryptography.KeyAgreementAlgorithm.X25519);
        var publicKey = key.PublicKey.Export(NSec.Cryptography.KeyBlobFormat.RawPublicKey);

        Assert.Equal(HttpStatusCode.NotFound, (await BrowserReaderFlows.AskAsync(browser, publicKey, RandomNumberGenerator.GetBytes(16))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(BrowserReaderFlows.Readers)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.DeleteAsync($"{BrowserReaderFlows.Readers}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"{BrowserReaderFlows.Requests}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(BrowserReaderFlows.PhoneGrants)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"{BrowserReaderFlows.PhoneGrants}/requests/{Guid.NewGuid()}")).StatusCode);
        browser.Headers["X-VS-Grant"] = Guid.NewGuid().ToString();
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/account/sealed/types")).StatusCode);
        await using var check = host.Contexts.For(userId);
        Assert.Equal(0, await check.BrowserReaderRequests.CountAsync());
    }
}
