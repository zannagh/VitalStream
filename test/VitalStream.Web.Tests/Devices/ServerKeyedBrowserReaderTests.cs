// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// An account whose server holds the keys has no browser readers: no requests, grants or sealed reads, and it keeps its
/// passphrase pages. They create server-keyed accounts and go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedBrowserReaderTests
{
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
        await using var context = host.Contexts.For(userId);
        Assert.Equal(0, await context.BrowserReaderRequests.CountAsync());
    }

    [PostgresFact]
    public async Task AnAccountWhoseServerHoldsTheKeys_HasNoRequestsForItsPhone()
    {
        await using var host = IdentityHost.Start();
        var (_, _, phone) = await PairedAsync(host);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"{PhoneGrants}/requests/{Guid.NewGuid()}")).StatusCode);
    }

    [PostgresFact]
    public async Task ServerKeyAccount_KeepsItsPassphrasePages()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PairedAsync(host);

        var data = await (await browser.GetAsync("/data")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("data-sealed-data", data, StringComparison.Ordinal);
        var context = await (await browser.GetAsync("/context")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-sealed-context", context, StringComparison.Ordinal);
        Assert.DoesNotContain("data-lock=\"reader\"", data, StringComparison.Ordinal);
        Assert.DoesNotContain("/js/sealed/data.js", data, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ServerKeyAccount_GetsNotFound()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PairedAsync(host);
        browser.Headers["X-VS-Grant"] = Guid.NewGuid().ToString();

        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/account/sealed/types")).StatusCode);
    }
}
