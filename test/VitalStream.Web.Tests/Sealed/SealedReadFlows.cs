// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Sealed;

/// <summary>A phone account with one browser reader in force, and its signed sealed reads.</summary>
internal static class SealedReadFlows
{
    public static async Task<GrantedReader> GrantedAsync(IdentityHost host, TimeSpan? lifetime = null)
    {
        var (userId, browser, phone) = await WithBrowserAsync(host);
        var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var approval = await RequestAsync(browser);
        var grant = Grant(userId, approval, now, "activity");
        grant = lifetime is { } span ? grant with { ExpiresAtMs = now + (long)span.TotalMilliseconds } : grant;
        var signed = chain.SignGrant(grant);
        var genesis = chain.Genesis(now);
        var listing = chain.Next(genesis, 2, now + 1000, signed);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, genesis, listing)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostGrantAsync(phone, Upload(approval, signed, grant))).StatusCode);
        var authKey = ReaderAuthKey.Derive(approval.AuthSecret, userId, approval.RequestId);
        return new GrantedReader(userId, browser, phone, chain, grant.GrantId, signed, listing, authKey, host.Clock);
    }

    /// <summary>A GET signed as the browser signs it; <paramref name="skewMs"/> moves its time off the server's clock.</summary>
    public static async Task<HttpResponseMessage> GetAsync(GrantedReader reader, string path, long skewMs = 0)
    {
        var at = reader.Clock.GetUtcNow().ToUnixTimeMilliseconds() + skewMs;
        var mac = ReaderAuthKey.Mac(reader.AuthKey, ReaderAuthKey.Message("GET", path, reader.GrantId, at));
        var headers = reader.Browser.Headers;
        (headers["X-VS-Grant"], headers["X-VS-Time"], headers["X-VS-Auth"]) = (reader.GrantId.ToString(), at.ToString(CultureInfo.InvariantCulture), Base64Url.EncodeToString(mac));
        try
        {
            return await reader.Browser.GetAsync(path);
        }
        finally
        {
            headers.Remove("X-VS-Grant");
            headers.Remove("X-VS-Time");
            headers.Remove("X-VS-Auth");
        }
    }

    // Made-up sealed samples under the chain's group key at epoch 1: the server opens nothing, so random bytes do.
    public static async Task SeedAsync(IdentityHost host, GrantedReader reader, string type, int count)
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
