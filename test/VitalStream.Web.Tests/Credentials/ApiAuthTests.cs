// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

[Trait("Db", "Postgres")]
public sealed class ApiAuthTests
{
    [PostgresFact]
    public async Task Api_IgnoresSessionCookies_AndNeedsNoOrigin()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser);
        var cookie = SessionPolicy.CookieName + "=" + browser.Session;

        using var anonymous = new SyntheticConsumer(host, string.Empty);
        using var withCookie = await anonymous.SendAsync(HttpMethod.Get, "/api/v1/me", r => r.Headers.Add("Cookie", cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, withCookie.StatusCode);
        Assert.Equal("Bearer", withCookie.Headers.WwwAuthenticate.ToString());
        using var upper = await anonymous.SendAsync(HttpMethod.Get, "/API/v1/me", r => r.Headers.Add("Cookie", cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, upper.StatusCode);

        using var consumer = new SyntheticConsumer(host, credential);
        using var crossSite = await consumer.SendAsync(HttpMethod.Get, "/api/v1/me", r => r.Headers.Add("Origin", "https://elsewhere.example"));
        Assert.Equal(HttpStatusCode.OK, crossSite.StatusCode);
        Assert.Equal("no-store", crossSite.Headers.CacheControl?.ToString());
        Assert.Equal(id, (await consumer.MeJsonAsync()).GetProperty("credentialId").GetGuid());
    }

    [PostgresFact]
    public async Task DeviceCredentials_AndMalformedOnes_AreUnknownHere()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser);
        var secret = SecretText(credential);

        foreach (var presented in new[]
        {
            "vsd_" + id.ToString("N") + "_" + secret,
            credential.ToUpperInvariant(),
            credential + "A",
            "vs_" + id.ToString("D") + "_" + secret,
            ApiCredentialToken.Format(Guid.NewGuid(), RandomNumberGenerator.GetBytes(32)),
        })
        {
            using var consumer = new SyntheticConsumer(host, presented);
            Assert.Equal(HttpStatusCode.Unauthorized, (await consumer.MeAsync()).StatusCode);
        }
    }

    [PostgresFact]
    public async Task WrongSecrets_AreLimitedPerCredential_ButTheRightOneStillWorks()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser);
        using var guesser = new SyntheticConsumer(host, ApiCredentialToken.Format(id, RandomNumberGenerator.GetBytes(32)));

        for (var i = 0; i < IdentityLimiters.CredentialFailuresPerWindow; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await guesser.MeAsync()).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await guesser.MeAsync()).StatusCode);
        using var consumer = new SyntheticConsumer(host, credential);
        Assert.Equal(HttpStatusCode.OK, (await consumer.MeAsync()).StatusCode);
    }

    [PostgresFact]
    public async Task AcceptedRequests_AreLimitedPerCredential()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (_, first) = await CreatedAsync(browser);
        var (_, second) = await CreatedAsync(browser);
        using var busy = new SyntheticConsumer(host, first);
        for (var i = 0; i < IdentityLimiters.CredentialRequestsPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await busy.MeAsync()).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await busy.MeAsync()).StatusCode);
        using var other = new SyntheticConsumer(host, second);
        Assert.Equal(HttpStatusCode.OK, (await other.MeAsync()).StatusCode);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await busy.MeAsync()).StatusCode);
    }

    [PostgresFact]
    public async Task OversizedBody_IsRefusedBeforeAuthentication()
    {
        await using var host = IdentityHost.Start();
        using var consumer = new SyntheticConsumer(host, string.Empty);
        using var response = await consumer.SendAsync(HttpMethod.Post, "/api/v1/me", r => r.Content = new ByteArrayContent(new byte[(64 * 1024) + 1]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [PostgresFact]
    public async Task FirstUse_AndEachNewNetwork_RaiseOneNotice_AndLastUseIsKept()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser);
        using var consumer = new SyntheticConsumer(host, credential);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => consumer.MeAsync()));
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "CredentialNewNetwork"));
        var row = await RowAsync(host, userId, id);
        Assert.Equal(new[] { CredentialNetwork.Unknown }, row.KnownNetworks);
        Assert.NotNull(row.LastUsedAt);

        var feed = await FeedAsync(browser);
        var notice = feed.GetProperty("notices").EnumerateArray().First(n => n.GetProperty("kind").GetString() == "CredentialNewNetwork");
        Assert.Equal(id, notice.GetProperty("credential").GetProperty("id").GetGuid());
    }

    [Fact]
    public void Networks_AreTruncated()
    {
        Assert.Equal("198.51.100.0/24", CredentialNetwork.Of(IPAddress.Parse("198.51.100.77")));
        Assert.Equal("198.51.100.0/24", CredentialNetwork.Of(IPAddress.Parse("::ffff:198.51.100.77")));
        Assert.Equal("2001:db8:1::/48", CredentialNetwork.Of(IPAddress.Parse("2001:db8:1:2:3:4:5:6")));
        Assert.Equal(CredentialNetwork.Unknown, CredentialNetwork.Of(null));
    }

    [Fact]
    public void Token_RoundTrips_AndRefusesMalformedText()
    {
        var id = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(32);
        var text = ApiCredentialToken.Format(id, secret);

        Assert.True(ApiCredentialToken.TryParse(text, out var parsedId, out var parsedSecret));
        Assert.Equal(id, parsedId);
        Assert.Equal(secret, parsedSecret);
        Assert.False(ApiCredentialToken.TryParse(null, out _, out _));
        Assert.False(ApiCredentialToken.TryParse(text[..^1], out _, out _));
        Assert.False(ApiCredentialToken.TryParse(text.Replace('_', '-'), out _, out _));
        Assert.False(ApiCredentialToken.TryParse("vs_" + new string('z', 32) + text[35..], out _, out _));
    }
}
