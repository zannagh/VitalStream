// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class PairingTests
{
    [PostgresFact]
    public async Task Pairing_NeedsAFreshPasskeySignIn_AndOffersUrlCodeAndBothFingerprints()
    {
        await using var host = IdentityHost.Start();
        var (userId, stale, _, _) = await SetUpAccountAsync(host);
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        Assert.Equal(HttpStatusCode.Forbidden, (await apple.PostAsync("/account/devices/pairing")).StatusCode);
        host.Clock.Advance(KeyVault.StepUpWindow + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Forbidden, (await stale.PostAsync("/account/devices/pairing")).StatusCode);

        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var offer = await browser.PostForJsonAsync("/account/devices/pairing");

        await using var context = host.Contexts.For(userId);
        var identity = (await context.Users.SingleAsync()).IdentityPublicKey!;
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        Assert.Equal(TestHost.PublicOrigin, offer.GetProperty("serverUrl").GetString());
        Assert.Equal(22, offer.GetProperty("code").GetString()!.Length);
        Assert.Equal(host.Clock.GetUtcNow() + DevicePolicy.PairingCodeLifetime, offer.GetProperty("expiresAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(Hex(SigningKeys.IdentityRole, identity), offer.GetProperty("identityKeyFingerprint").GetString());
        Assert.Equal(Hex(SigningKeys.QueueSigningRole, instance.QueueSigningPublicKey), offer.GetProperty("queueSigningKeyFingerprint").GetString());
        for (var i = 1; i < DevicePolicy.MaxLivePairingCodes; i++)
        {
            await browser.PostForJsonAsync("/account/devices/pairing");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.PostAsync("/account/devices/pairing")).StatusCode);
    }

    [PostgresFact]
    public async Task Code_EnrollsOnePhoneOnce_ARetryGetsTheSameDevice_AndAnotherPhoneIsRefused()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, passphrase, _) = await SetUpAccountAsync(host);
        await UnlockTests.UnlockAsync(browser, passphrase);
        var code = (await browser.PostForJsonAsync("/account/devices/pairing")).GetProperty("code").GetString()!;
        using var phone = SyntheticPhone.Unenrolled(host);
        using var thief = SyntheticPhone.Unenrolled(host);

        var first = await DeviceIdAsync(await phone.EnrollAsync(code));
        var retry = await DeviceIdAsync(await phone.EnrollAsync(code));
        using var other = await thief.EnrollAsync(code);

        Assert.Equal(first, retry);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        var enrolled = Assert.Single((await FeedAsync(browser)).GetProperty("notices").EnumerateArray(), n => n.GetProperty("kind").GetString() == "DeviceEnrolled");
        Assert.Equal("SyntheticPhone1,1", enrolled.GetProperty("device").GetProperty("model").GetString());
        Assert.False(enrolled.GetProperty("device").TryGetProperty("id", out _));
        var listed = await (await browser.GetAsync("/account/devices")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(first, Assert.Single(listed.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [PostgresFact]
    public async Task Enrollment_RefusesExpiredCodesBadKeysAndReusedSecrets()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, passphrase, _) = await SetUpAccountAsync(host);
        await UnlockTests.UnlockAsync(browser, passphrase);
        using var paired = await SyntheticPhone.PairAsync(host, browser);
        using var phone = SyntheticPhone.Unenrolled(host);
        var code = (await browser.PostForJsonAsync("/account/devices/pairing")).GetProperty("code").GetString()!;

        Assert.Equal(HttpStatusCode.Forbidden, (await phone.EnrollAsync(code, SyntheticPhone.EnrollBody(code, paired.Secret))).StatusCode);
        var badKey = new { code, model = "SyntheticPhone1,1", osVersion = "0.0", publicKey = new byte[32], secretHash = new byte[32] };
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.EnrollAsync(code, badKey)).StatusCode);
        var longModel = new { code, model = new string('x', 65), osVersion = "0.0", publicKey = new byte[32], secretHash = new byte[32] };
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.EnrollAsync(code, longModel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.EnrollAsync(RandomCode())).StatusCode);
        host.Clock.Advance(DevicePolicy.PairingCodeLifetime);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.EnrollAsync(code)).StatusCode);
    }

    [PostgresFact]
    public async Task PhonePairing_UnlocksOnTheSameEndpoint_AndEndsItsSessionWithTheCode()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, passphrase, _) = await SetUpAccountAsync(host);
        using var phoneSession = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.Forbidden, (await UnlockTests.UnlockAsync(phoneSession, "wrong " + passphrase)).StatusCode);
        await UnlockTests.UnlockAsync(phoneSession, passphrase);

        var offer = await phoneSession.PostForJsonAsync("/account/devices/pairing", new { endSession = true });

        Assert.Null(phoneSession.Session);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phoneSession.GetAsync("/account/unlock")).StatusCode);
        using var phone = SyntheticPhone.Unenrolled(host);
        Assert.Equal(HttpStatusCode.OK, (await phone.EnrollAsync(offer.GetProperty("code").GetString()!)).StatusCode);
    }

    internal static string RandomCode() => System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    private static async Task<Guid> DeviceIdAsync(HttpResponseMessage response)
    {
        using (response)
        {
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deviceId").GetGuid();
        }
    }

    private static string Hex(string role, byte[] key) => Convert.ToHexStringLower(SigningKeys.Fingerprint(role, key));
}
