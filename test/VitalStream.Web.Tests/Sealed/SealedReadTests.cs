// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Sealed;

/// <summary><c>/account/sealed</c>: the API's sealed reads for a browser reader whose grant is in force (docs/web-reading.md).</summary>
[Trait("Db", "Postgres")]
public sealed class SealedReadTests
{
    private const string Steps = "HKQuantityTypeIdentifierStepCount";

    private const string HeartRate = "HKQuantityTypeIdentifierHeartRate";

    private const long Day = 86_400_000_000;

    [PostgresFact]
    public async Task Reader_GetsItsGroupsSealed_InTheApiShape_WithThePhonesWraps()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;
        await SealedReadFlows.SeedAsync(host, reader, Steps, 2);
        await SealedReadFlows.SeedAsync(host, reader, HeartRate, 1);

        var grant = await (await SealedReadFlows.GetAsync(reader, "/account/sealed/grant")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(reader.Signed, grant.GetProperty("grant").GetBytesFromBase64());
        Assert.Equal(reader.Manifest, grant.GetProperty("manifest").GetBytesFromBase64());

        var page = await (await SealedReadFlows.GetAsync(reader, $"/account/sealed/samples?type={Steps}&fromUs=0&toUs={Day}")).Content.ReadFromJsonAsync<JsonElement>();
        var keys = page.GetProperty("keys");
        Assert.Equal(reader.GrantId, keys.GetProperty("credentialId").GetGuid());
        Assert.Equal("activity", Assert.Single(keys.GetProperty("groups").EnumerateArray()).GetProperty("group").GetString());
        Assert.Equal(2, page.GetProperty("records").EnumerateArray().Count(r => r.GetProperty("ciphertext").ValueKind == JsonValueKind.String));

        // A group the grant does not open: 403, without the mark that makes the browser forget its key.
        var unopened = await SealedReadFlows.GetAsync(reader, $"/account/sealed/samples?type={HeartRate}&fromUs=0&toUs={Day}");
        Assert.Equal(HttpStatusCode.Forbidden, unopened.StatusCode);
        Assert.False(unopened.Headers.Contains("X-VS-Reader"));
        Assert.Equal(HttpStatusCode.NotFound, (await SealedReadFlows.GetAsync(reader, "/account/sealed/changes")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SealedReadFlows.GetAsync(reader, $"/account/sealed/samples?type={Steps}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SealedReadFlows.GetAsync(reader, $"/account/sealed/samples?type={Steps}&fromUs=0&toUs={(31 * Day) + 1}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SealedReadFlows.GetAsync(reader, $"/account/sealed/samples?type={Steps}&fromUs=0&toUs={31 * Day}")).StatusCode);
        var types = await (await SealedReadFlows.GetAsync(reader, "/account/sealed/types")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal([Steps], types.GetProperty("types").EnumerateArray().Select(t => t.GetProperty("type").GetString()));

        await using var context = host.Contexts.For(reader.UserId);
        Assert.NotNull((await context.BrowserGrants.SingleAsync()).LastUsedAt);
    }

    [PostgresFact]
    public async Task Reads_AreRefused_WithoutAGrantInForce()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;
        const string path = "/account/sealed/types";

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Browser.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SealedReadFlows.GetAsync(reader with { AuthKey = new byte[32] }, path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SealedReadFlows.GetAsync(reader with { GrantId = Guid.NewGuid() }, path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SealedReadFlows.GetAsync(reader, path)).StatusCode);

        // Stopped from the web: refused at once, although the manifest still lists the grant.
        Assert.Equal(HttpStatusCode.NoContent, (await reader.Browser.DeleteAsync($"{Readers}/{reader.GrantId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SealedReadFlows.GetAsync(reader, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SealedReadFlows.GetAsync(reader, "/account/sealed/grant")).StatusCode);
    }

    [PostgresFact]
    public async Task Reads_AreRefused_OnceTheManifestNoLongerListsTheGrant()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;
        var later = host.Clock.GetUtcNow().ToUnixTimeMilliseconds() + 5000;

        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(reader.Phone, reader.Chain.Next(reader.Manifest, 3, later))).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await SealedReadFlows.GetAsync(reader, "/account/sealed/types")).StatusCode);
        var listed = await (await reader.Phone.GetAsync(PhoneGrants)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(listed.EnumerateArray());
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
