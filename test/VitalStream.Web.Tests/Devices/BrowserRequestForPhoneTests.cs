// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The phone fetches a browser's request by the QR's id before it shows it as approvable (docs/web-reading.md): state,
/// public key, secret hash, times and which browser asked, in fixed words.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class BrowserRequestForPhoneTests
{
    [PostgresFact]
    public async Task ThePhoneGetsTheRequest_AsTheBrowserSentIt_UntilItIsGranted()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PhoneAccounts.WithBrowserAsync(host);
        var approval = await RequestAsync(browser);

        var response = await phone.GetAsync($"{PhoneGrants}/requests/{approval.RequestId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var view = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(approval.RequestId, view.GetProperty("requestId").GetGuid());
        Assert.Equal("pending", view.GetProperty("state").GetString());
        Assert.Equal(approval.PublicKey, view.GetProperty("publicKey").GetBytesFromBase64());
        Assert.Equal(SHA256.HashData(approval.Secret), view.GetProperty("secretHash").GetBytesFromBase64());
        Assert.Equal(host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), view.GetProperty("createdAtMs").GetInt64());
        Assert.True(view.GetProperty("expiresAtMs").GetInt64() > view.GetProperty("createdAtMs").GetInt64());
        Assert.Equal("Unknown browser", view.GetProperty("browser").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"{PhoneGrants}/requests/{Guid.NewGuid()}")).StatusCode);
    }

    [PostgresFact]
    public async Task AnotherAccountsPhone_CannotFetchTheRequest()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PhoneAccounts.WithBrowserAsync(host);
        var (_, _, otherPhone) = await PhoneAccounts.WithBrowserAsync(host);
        var approval = await RequestAsync(browser);

        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync($"{PhoneGrants}/requests/{approval.RequestId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherPhone.GetAsync($"{PhoneGrants}/requests/{approval.RequestId}")).StatusCode);
    }

    [PostgresFact]
    public async Task AnAccountWhoseServerHoldsTheKeys_HasNoRequestsForItsPhone()
    {
        await using var host = IdentityHost.Start();
        var (_, _, phone) = await PairedAsync(host);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"{PhoneGrants}/requests/{Guid.NewGuid()}")).StatusCode);
    }
}
