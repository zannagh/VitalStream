// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Web.Identity;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Accounts made by phone setup, and their setup QR.</summary>
internal static class PhoneSetupFlows
{
    /// <summary>The owner who claimed the instance, signed in with the passkey just made, and (unless told otherwise) consented.</summary>
    public static async Task<(Guid UserId, Browser Browser)> OwnerAsync(IdentityHost host, bool consent = true)
    {
        using var key = new SoftwareAuthenticator();
        var browser = host.NewBrowser();
        using var claimed = await PasskeyFlows.ClaimAsync(browser, key, await host.SetupTokenAsync());
        claimed.EnsureSuccessStatusCode();
        var account = await claimed.Content.ReadFromJsonAsync<JsonElement>();
        if (consent)
        {
            await ConsentAsync(browser);
        }

        return (account.GetProperty("id").GetGuid(), browser);
    }

    /// <summary>The owner agrees to the current health-data consent, as the setup page asks first.</summary>
    public static async Task ConsentAsync(Browser browser)
    {
        using var consented = await browser.PostAsync("/account/setup/consent", new { consent = true, consentVersion = ConsentText.Version });
        consented.EnsureSuccessStatusCode();
    }

    /// <summary>What the phone sends to finish setup: <paramref name="genesis"/>, a seal per key it lists, and the recovery seal.</summary>
    public static object CompleteBody(SyntheticPhoneChain chain, byte[] genesis, bool skipAGroup = false) => new
    {
        manifest = genesis,
        seals = chain.Groups.Skip(skipAGroup ? 1 : 0)
            .Select(g => new { target = g.Group, groupEpoch = g.GroupEpoch, publicKey = g.PublicKey, @sealed = RandomNumberGenerator.GetBytes(80) })
            .Append(new { target = "identity", groupEpoch = 0L, publicKey = chain.IdentityPublicKey, @sealed = RandomNumberGenerator.GetBytes(80) }),
        recovery = new { recoveryId = Guid.NewGuid(), @sealed = RandomNumberGenerator.GetBytes(80), verifier = RandomNumberGenerator.GetBytes(32) },
    };

    /// <summary>The setup phone sends its genesis with seals; the chain must name the phone's device as its phone.</summary>
    public static Task<HttpResponseMessage> CompleteAsync(SyntheticPhone phone, object body) =>
        phone.SendAsync(HttpMethod.Post, "/sync/v1/setup/complete", body: body);

    /// <summary>The setup QR's fields, from a browser whose step-up holds.</summary>
    public static async Task<JsonElement> QrAsync(Browser browser)
    {
        var view = await browser.PostForJsonAsync("/account/setup/qr");
        return JsonDocument.Parse(view.GetProperty("qr").GetString()!).RootElement.Clone();
    }

    public static async Task<string> CodeAsync(Browser browser) => (await QrAsync(browser)).GetProperty("code").GetString()!;

    /// <summary>
    /// An account made by phone setup with its phone's genesis committed: the fixture for tests that only need an account with
    /// keys. The returned phone is the one that finished setup, <c>Genesis</c> what it keeps. The first account of an
    /// instance is its owner (<paramref name="owner"/>); any other account is seeded, as a member is. The phone enrols with
    /// <paramref name="deviceKey"/> if given, so the test can open what is sealed to it.
    /// </summary>
    public static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone, MovedChange2 Genesis)> ReadyAsync(
        IdentityHost host, bool owner = false, NSec.Cryptography.Key? deviceKey = null)
    {
        var (userId, browser) = owner ? await OwnerAsync(host) : await SeededAsync(host);
        var phone = await EnrolledAsync(host, browser, deviceKey);
        var genesis = PhoneKeyFlows.SignedGenesis(userId, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        using var done = await CompleteAsync(phone, genesis.Body);
        Assert.Equal(System.Net.HttpStatusCode.OK, done.StatusCode);
        return (userId, browser, phone, genesis);
    }

    /// <summary><see cref="ReadyAsync"/> without the genesis: the account, its signed-in browser and the phone that finished setup.</summary>
    public static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone)> PairedAsync(IdentityHost host)
    {
        var (userId, browser, phone, _) = await ReadyAsync(host);
        return (userId, browser, phone);
    }

    /// <summary>
    /// An account made by phone setup whose phone signs with the returned chain's keys: the chain's genesis, signed at
    /// <paramref name="genesisAtMs"/> (a second ago unless given), finished setup and is returned, so the test's next
    /// manifests follow it; a run the chain starts at that time begins with the same bytes. The caller disposes the chain.
    /// </summary>
    public static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone, SyntheticPhoneChain Chain, byte[] Genesis)> ChainedAsync(
        IdentityHost host, long? genesisAtMs = null)
    {
        var (userId, browser) = await SeededAsync(host);
        var phone = await EnrolledAsync(host, browser);
        var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        var genesis = chain.Genesis(genesisAtMs ?? host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        using var done = await CompleteAsync(phone, CompleteBody(chain, genesis));
        Assert.Equal(System.Net.HttpStatusCode.OK, done.StatusCode);
        return (userId, browser, phone, chain, genesis);
    }

    /// <summary>A phone enrolled with a fresh setup code from <paramref name="browser"/>, with <paramref name="deviceKey"/> if given.</summary>
    public static async Task<SyntheticPhone> EnrolledAsync(IdentityHost host, Browser browser, NSec.Cryptography.Key? deviceKey = null)
    {
        var phone = SyntheticPhone.Unenrolled(host);
        using var enrolled = await phone.EnrolForSetupAsync(await CodeAsync(browser), deviceKey);
        enrolled.EnsureSuccessStatusCode();
        return phone;
    }

    /// <summary>A seeded account that opted in to phone keys but has no phone manifest yet (awaiting its phone), with a signed-in browser.</summary>
    public static async Task<(Guid UserId, Browser Browser)> SeededAsync(IdentityHost host)
    {
        // As AccountCreator does: the opt-in is anchored before the user row commits.
        var userId = Guid.NewGuid();
        var now = host.Clock.GetUtcNow();
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        await anchors.StartCheck;
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        await using (var context = host.Contexts.For(userId))
        {
            context.Users.Add(new User
            {
                Id = userId,
                Name = "Synthetic Member",
                CreatedAt = now,
                KeyAuthority = KeyAuthority.Phone,
                AccountState = AccountState.AwaitingPhone,
                AccountStateSince = now,
            });
            await context.SaveChangesAsync();
        }

        var browser = await IdentityFlows.SignedInAsync(host, userId);
        await ConsentAsync(browser);
        return (userId, browser);
    }
}
