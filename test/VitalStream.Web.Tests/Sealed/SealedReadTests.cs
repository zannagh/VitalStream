// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Sealed;

/// <summary><c>/account/sealed</c>: the API's sealed reads for a browser reader whose grant is in force (docs/web-reading.md).</summary>
[Trait("Db", "Postgres")]
public sealed class SealedReadTests
{
    private const string Steps = "HKQuantityTypeIdentifierStepCount";

    private const string HeartRate = "HKQuantityTypeIdentifierHeartRate";

    [PostgresFact]
    public async Task Reader_GetsItsGroupsSealed_InTheApiShape_WithThePhonesWraps()
    {
        await using var host = IdentityHost.Start();
        var reader = await GrantedAsync(host);
        using var chain = reader.Chain;
        await SeedAsync(host, reader, Steps, 2);
        await SeedAsync(host, reader, HeartRate, 1);

        var grant = await (await GetAsync(reader, "/account/sealed/grant")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(reader.Signed, grant.GetProperty("grant").GetBytesFromBase64());
        Assert.Equal(reader.Manifest, grant.GetProperty("manifest").GetBytesFromBase64());

        var page = await (await GetAsync(reader, $"/account/sealed/samples?type={Steps}")).Content.ReadFromJsonAsync<JsonElement>();
        var keys = page.GetProperty("keys");
        Assert.Equal(reader.GrantId, keys.GetProperty("credentialId").GetGuid());
        Assert.Equal("activity", Assert.Single(keys.GetProperty("groups").EnumerateArray()).GetProperty("group").GetString());
        Assert.Equal(2, page.GetProperty("records").EnumerateArray().Count(r => r.GetProperty("ciphertext").ValueKind == JsonValueKind.String));

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(reader, $"/account/sealed/samples?type={HeartRate}")).StatusCode);
        var changes = await (await GetAsync(reader, "/account/sealed/changes")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.All(changes.GetProperty("records").EnumerateArray(), r => Assert.Equal("activity", r.GetProperty("group").GetString()));
        var types = await (await GetAsync(reader, "/account/sealed/types")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal([Steps], types.GetProperty("types").EnumerateArray().Select(t => t.GetProperty("type").GetString()));

        await using var context = host.Contexts.For(reader.UserId);
        Assert.NotNull((await context.BrowserGrants.SingleAsync()).LastUsedAt);
    }

    [PostgresFact]
    public async Task Reads_AreRefused_WithoutAGrantInForce()
    {
        await using var host = IdentityHost.Start();
        var reader = await GrantedAsync(host);
        using var chain = reader.Chain;
        const string path = "/account/sealed/types";

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Browser.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(reader with { GrantId = Guid.NewGuid() }, path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(reader, path)).StatusCode);

        // Stopped from the web: refused at once, although the manifest still lists the grant.
        Assert.Equal(HttpStatusCode.NoContent, (await reader.Browser.DeleteAsync($"{Readers}/{reader.GrantId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(reader, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(reader, "/account/sealed/grant")).StatusCode);
    }

    [PostgresFact]
    public async Task Reads_AreRefused_OnceTheManifestNoLongerListsTheGrant()
    {
        await using var host = IdentityHost.Start();
        var reader = await GrantedAsync(host);
        using var chain = reader.Chain;
        var later = host.Clock.GetUtcNow().ToUnixTimeMilliseconds() + 5000;

        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(reader.Phone, reader.Chain.Next(reader.Manifest, 3, later))).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(reader, "/account/sealed/types")).StatusCode);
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

    private static async Task<GrantedReader> GrantedAsync(IdentityHost host)
    {
        var (userId, browser, phone) = await WithBrowserAsync(host);
        var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var approval = await RequestAsync(browser);
        var grant = Grant(userId, approval, now, "activity");
        var signed = chain.SignGrant(grant);
        var genesis = chain.Genesis(now);
        var listing = chain.Next(genesis, 2, now + 1000, signed);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, genesis, listing)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostGrantAsync(phone, Upload(approval, signed, grant))).StatusCode);
        return new GrantedReader(userId, browser, phone, chain, grant.GrantId, signed, listing);
    }

    private static async Task<HttpResponseMessage> GetAsync(GrantedReader reader, string path)
    {
        reader.Browser.Headers["X-VS-Grant"] = reader.GrantId.ToString();
        try
        {
            return await reader.Browser.GetAsync(path);
        }
        finally
        {
            reader.Browser.Headers.Remove("X-VS-Grant");
        }
    }

    // Made-up sealed samples under the chain's group key at epoch 1: the server opens nothing, so random bytes do.
    private static async Task SeedAsync(IdentityHost host, GrantedReader reader, string type, int count)
    {
        var group = Crypto.TypeGroups.Vs1TypeGroups.GroupByType[type];
        var typeGroup = Core.Data.TypeGroupNames.Parse(group);
        await using var context = host.Contexts.For(reader.UserId);
        if (!await context.GroupKeys.AnyAsync(k => k.Group == typeGroup && k.GroupEpoch == 1))
        {
            var publicKey = reader.Chain.Groups.Single(g => g.Group == group).PublicKey;
            context.GroupKeys.Add(new GroupKey { UserId = reader.UserId, Group = typeGroup, GroupEpoch = 1, PublicKey = publicKey, WrappedPrivateKey = RandomNumberGenerator.GetBytes(32) });
        }

        var dataKey = new DataKey
        {
            Id = Guid.NewGuid(), UserId = reader.UserId, Group = typeGroup, GroupEpoch = 1,
            HpkeEnc = RandomNumberGenerator.GetBytes(32), WrappedDek = RandomNumberGenerator.GetBytes(48), CommitTag = RandomNumberGenerator.GetBytes(32),
        };
        context.DataKeys.Add(dataKey);
        for (var i = 0; i < count; i++)
        {
            context.Samples.Add(new Sample
            {
                UserId = reader.UserId, Uuid = Guid.NewGuid(), Type = type, Group = typeGroup, StartUs = 1000 + i, EndUs = 2000 + i,
                SourceId = Guid.NewGuid(), PayloadVersion = 1, DataKeyId = dataKey.Id, Nonce = RandomNumberGenerator.GetBytes(12),
                Ciphertext = RandomNumberGenerator.GetBytes(64), UploadedByDevice = reader.Phone.DeviceId, UploadedAt = host.Clock.GetUtcNow(),
            });
        }

        await context.SaveChangesAsync();
    }
}
