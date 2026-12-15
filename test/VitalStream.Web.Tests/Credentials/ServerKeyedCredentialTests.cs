// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// Credential behaviour that only a server-keyed account has (the server wraps the group keys for the credential, and a
/// leaked revocation rotates them). They create server-keyed accounts and go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedCredentialTests
{
    [PostgresFact]
    public async Task ReadableGroups_FollowTheKeysTheSecretOpens_NotTheScopes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["vitals", "sleep"]));
        using var consumer = new SyntheticConsumer(host, credential);
        Assert.Equal(["sleep", "vitals"], await consumer.ReadableGroupsAsync());

        await using (var context = host.Contexts.For(userId))
        {
            await context.KeyWraps.Where(w => w.CredentialId == id && w.Group == TypeGroup.Sleep).ExecuteDeleteAsync();
        }

        Assert.Equal(["vitals"], await consumer.ReadableGroupsAsync());
    }

    [PostgresFact]
    public async Task AUsersRowPutBackWithAnOlderKeyEpoch_DoesNotReviveStoppedCredentials()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (_, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));

        // The anchor holds a key change to the next epoch; the users row (as if put back from a backup) still shows the older one.
        await AnchorNextKeyEpochAsync(host, userId);

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
    }

    [PostgresFact]
    public async Task Create_RefusesUnknownBlockedAndUnconsentedScopes_AndLongLifetimes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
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

        var (id, credential) = await CreatedAsync(browser, Body(read: [], writes: ["vitals", Glucose], consent: [Glucose]));
        Assert.Equal(new[] { "write:" + Glucose, "write:vitals" }, (await RowAsync(host, userId, id)).Scopes);
        Assert.Empty(await ReadableGroupsAsync(host, userId, id));
    }

    [PostgresFact]
    public async Task Revoke_IsImmediate_RemovesKeyMaterial_AndNeedsAReason()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, credential));
        host.Clock.Advance(KeyVault.StepUpWindow + TimeSpan.FromSeconds(1));

        Assert.Equal(HttpStatusCode.BadRequest, (await RevokeAsync(browser, id, "because")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RevokeAsync(browser, id, "leaked")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, credential));
        var row = await RowAsync(host, userId, id);
        Assert.NotNull(row.RevokedAt);
        Assert.False(row.RevokedForCause);
        Assert.Empty(await WrapsAsync(host, userId, id));
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "CredentialRevoked"));
    }

    // Anchors a manifest of the next key epoch, with a new identity key cross-signed by the account's unlocked one, as a
    // key change did; the database is left as it was.
    private static async Task AnchorNextKeyEpochAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync();
        var stored = ManifestSigner.Decode(user.Manifest!);
        using var next = SigningKeys.Create();
        var nextPublic = SigningKeys.PublicKeyBytes(next);
        var epoch = user.KeyEpoch + 1;
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var session = vault.Sessions().Single();
        Assert.True(vault.TryUse(session, userId, k => ManifestSigner.CrossSign(k.IdentityKey!, userId, nextPublic, epoch, forCause: false), out var crossSigned));
        var manifest = new KeyManifest(userId, epoch, stored.Counter + 1, nextPublic, stored.QueueSigningPublicKey, stored.Groups, user.IdentityPublicKey, crossSigned);
        var signed = ManifestSigner.Sign(manifest, next);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        anchors.Propose(userId, signed);
        anchors.Confirm(userId, signed);
    }
}
