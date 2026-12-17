// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.NoticeTests;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

[Trait("Db", "Postgres")]
public sealed class CredentialManagementTests
{
    [PostgresFact]
    public async Task Create_NeedsAFreshPasskeySignIn_AndShowsTheCredentialOnce()
    {
        await using var host = IdentityHost.Start();
        var (userId, stale) = await AccountAsync(host);
        host.Clock.Advance(RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Forbidden, (await CreateAsync(stale)).StatusCode);

        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["vitals", "sleep"], days: 30));

        Assert.Matches("^vs_[0-9a-f]{32}_[A-Za-z0-9_-]{43}$", credential);
        Assert.StartsWith("vs_" + id.ToString("N") + "_", credential, StringComparison.Ordinal);
        var row = await RowAsync(host, userId, id);
        Assert.Equal(new[] { "read:sleep", "read:vitals" }, row.Scopes);
        Assert.Equal(host.Clock.GetUtcNow().AddDays(30).ToUnixTimeSeconds(), row.ExpiresAt.ToUnixTimeSeconds());
        var listed = await (await browser.GetAsync("/account/credentials")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(SecretText(credential), listed, StringComparison.Ordinal);
        Assert.Contains("CredentialCreated", await NoticeKindsAsync(browser));
    }

    [PostgresFact]
    public async Task Create_RefusesUnknownBlockedAndUnconsentedScopes_AndLongLifetimes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await AccountAsync(host);
        const string Glucose = "HKQuantityTypeIdentifierBloodGlucose";

        foreach (var body in new[]
        {
            Body(read: ["Vitals"]),
            Body(read: []),
            Body(writes: ["HKQuantityTypeIdentifierInsulinDelivery"], consent: ["HKQuantityTypeIdentifierInsulinDelivery"]),
            Body(writes: [Glucose]),
            Body(writes: ["vitals"], consent: [Glucose]),
            Body(writes: ["HKQuantityTypeIdentifierStepCount"], consent: ["HKQuantityTypeIdentifierStepCount"]),
            Body(days: 366),
            Body(days: 0),
            Body(name: " "),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(browser, body)).StatusCode);
        }

        // A phone-keyed account takes a writer of the standard types only, and its client brings the key it signs with.
        using var signer = SigningKeys.Create();
        var signingKey = Convert.ToBase64String(SigningKeys.PublicKeyBytes(signer));
        using (var restricted = await CreateAsync(browser, WriterBody(["vitals", Glucose], signingKey, [Glucose])))
        {
            Assert.Equal(HttpStatusCode.Conflict, restricted.StatusCode);
        }

        var (id, _) = await CreatedAsync(browser, WriterBody(["vitals"], signingKey));
        Assert.Equal(new[] { "write:vitals" }, (await RowAsync(host, userId, id)).Scopes);
        Assert.Empty(await ReadableGroupsAsync(host, userId, id));
    }

    [PostgresFact]
    public async Task OtherAccounts_CannotListRevokeOrSeeACredential()
    {
        await using var host = IdentityHost.Start();
        var (userId, alice) = await AccountAsync(host);
        var (_, bob) = await AccountAsync(host);
        var (id, credential) = await CreatedAsync(alice);

        var bobs = await (await bob.GetAsync("/account/credentials")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(bobs.EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await RevokeAsync(bob, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RevokeAsync(bob, id, "leaked")).StatusCode);
        Assert.DoesNotContain(id.ToString(), (await FeedAsync(bob)).ToString(), StringComparison.Ordinal);

        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, credential));
        Assert.Null((await RowAsync(host, userId, id)).RevokedAt);
    }

    [PostgresFact]
    public async Task Revoke_IsImmediate_RemovesKeyMaterial_AndNeedsAReason()
    {
        await using var host = IdentityHost.Start();
        var (moved, id, credential) = await CredentialGrantFlows.GrantedReaderAsync(host);
        var (userId, browser) = (moved.UserId, moved.Browser);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, credential));
        host.Clock.Advance(RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1));

        Assert.Equal(HttpStatusCode.BadRequest, (await RevokeAsync(browser, id, "because")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RevokeAsync(browser, id, "leaked")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, credential));
        var row = await RowAsync(host, userId, id);
        Assert.NotNull(row.RevokedAt);
        Assert.False(row.RevokedForCause);
        Assert.Empty((await GrantedKeysAsync(host, userId, id)).Wraps);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "CredentialRevoked"));
    }

    [PostgresFact]
    public async Task ALeakedReader_OfAPhoneKeyedAccount_IsCutOffAtOnce()
    {
        await using var host = IdentityHost.Start();
        var (moved, id, credential) = await CredentialGrantFlows.GrantedReaderAsync(host);
        using var consumer = new SyntheticConsumer(host, credential);
        Assert.Equal(HttpStatusCode.OK, (await consumer.MeAsync()).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(moved.Browser, id, "leaked")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await consumer.MeAsync()).StatusCode);
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, credential));
        var row = await RowAsync(host, moved.UserId, id);
        Assert.True(row.RevokedAt is not null && row.RevokedForCause);
        var (grants, wraps) = await GrantedKeysAsync(host, moved.UserId, id);
        Assert.Empty(grants);
        Assert.Empty(wraps);
    }

    [PostgresFact]
    public async Task ExpiredCredential_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (_, browser) = await AccountAsync(host);
        var (_, credential) = await CreatedAsync(browser, Body(days: 1));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, credential));

        host.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, credential));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, ApiCredentialToken.Format(Guid.Parse(credential[3..35]), new byte[32])));
    }

    private static object WriterBody(string[] writes, string signingKey, string[]? consent = null) =>
        new { name = "Synthetic writer", readGroups = Array.Empty<string>(), writes, readsOwnWrites = false, consentedRestrictedTypes = consent, signingKey };
}
