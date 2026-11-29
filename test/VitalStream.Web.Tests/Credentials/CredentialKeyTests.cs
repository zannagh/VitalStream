// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// Read scopes are cryptographic: a credential holds wraps of its groups' keys only, under an access key that only its
/// secret (or the root key) opens; group rotations carry the remaining credentials along, and revoking one as leaked
/// rotates its groups so it never gets their new keys.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class CredentialKeyTests
{
    [PostgresFact]
    public async Task Credential_HoldsWrapsOfItsGroupsOnly_AndTheVerifierIsNotTheKek()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["vitals", "sleep"]));

        var wraps = await WrapsAsync(host, userId, id);
        Assert.Equal(new[] { TypeGroup.Sleep, TypeGroup.Vitals }.Order(), wraps.Select(w => w.Group!.Value).Order());
        Assert.All(wraps, w => Assert.Equal(KeyWrapKind.Credential, w.Kind));
        Assert.Equal(["sleep", "vitals"], await ReadableGroupsAsync(host, userId, id, credential));

        var row = await RowAsync(host, userId, id);
        var secret = Secret(credential);
        Assert.Equal(CredentialWraps.ComputeVerifier(secret, id), row.Verifier);
        var opened = CredentialAccessKey.OpenWithSecret(new WrapHeader(userId, id, row.KeyEpoch), secret, new WrappedKey(null, row.AccessWrapNonce!, row.AccessWrapCiphertext!));
        opened.Dispose();
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            CredentialAccessKey.OpenWithSecret(new WrapHeader(userId, id, row.KeyEpoch), row.Verifier, new WrappedKey(null, row.AccessWrapNonce!, row.AccessWrapCiphertext!)));
    }

    [PostgresFact]
    public async Task ScopeAddedInTheDatabase_GrantsNoKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["sleep"]));
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Scopes, new[] { "read:sleep", "read:vitals" }));
        }

        Assert.Equal(["sleep"], await ReadableGroupsAsync(host, userId, id, credential));
    }

    [PostgresFact]
    public async Task ScopeAddedInTheDatabase_EarnsNoWrapAtTheNextRotation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["sleep"]));
        await SetScopesAsync(host, userId, id, ["read:sleep", "read:vitals"]);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        Assert.DoesNotContain(await WrapsAsync(host, userId, id), w => w.Group == TypeGroup.Vitals);
        Assert.DoesNotContain("vitals", await ReadableGroupsAsync(host, userId, id, credential));
    }

    [PostgresFact]
    public async Task ScopeRemovedInTheDatabase_LeakedRevokeStillRotatesThatGroup()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, Body(read: ["vitals", "sleep"]));
        await SetScopesAsync(host, userId, id, ["read:sleep"]);

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id, "leaked")).StatusCode);

        Assert.Equal(2, await NewestEpochAsync(host, userId, TypeGroup.Vitals));
        Assert.Equal(2, await NewestEpochAsync(host, userId, TypeGroup.Sleep));
    }

    [PostgresFact]
    public async Task ScopeRemovedInTheDatabase_RoutineThenLeakedRevokeStillRotatesThatGroup()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, Body(read: ["vitals"]));
        await SetScopesAsync(host, userId, id, ["read:sleep"]);

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id, "leaked")).StatusCode);

        Assert.Equal(2, await NewestEpochAsync(host, userId, TypeGroup.Vitals));
    }

    [PostgresFact]
    public async Task CorruptKeyMaterialOfOneCredential_IsSkippedAndNoticed_AndTheRotationGoesOn()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (brokenId, _) = await CreatedAsync(browser, Body(read: ["vitals"]));
        var (goodId, good) = await CreatedAsync(browser, Body(read: ["vitals"]));
        await using (var context = host.Contexts.For(userId))
        {
            var sealedKey = (await RowAsync(host, userId, brokenId)).SealedAccessKey!;
            sealedKey[^1] ^= 1;
            await context.ApiCredentials.Where(c => c.Id == brokenId)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.SealedAccessKey, sealedKey));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        Assert.Equal([1], (await WrapsAsync(host, userId, brokenId)).Select(w => w.GroupEpoch!.Value));
        Assert.Equal([1, 2], (await WrapsAsync(host, userId, goodId)).Select(w => w.GroupEpoch!.Value).Order());
        Assert.Equal(["vitals"], await ReadableGroupsAsync(host, userId, goodId, good));
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "CredentialKeyUnusable"));
    }

    [PostgresFact]
    public async Task GroupRotation_WrapsTheNewKeyForLiveCredentialsOfThatGroup()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (vitalsId, vitals) = await CreatedAsync(browser, Body(read: ["vitals"]));
        var (sleepId, _) = await CreatedAsync(browser, Body(read: ["sleep"]));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        Assert.Equal([1, 2], (await WrapsAsync(host, userId, vitalsId)).Select(w => w.GroupEpoch!.Value).Order());
        Assert.Single(await WrapsAsync(host, userId, sleepId));
        Assert.Equal(["vitals"], await ReadableGroupsAsync(host, userId, vitalsId, vitals));
    }

    [PostgresFact]
    public async Task RevokeAsLeaked_RotatesItsGroups_AndOnlyTheOthersGetTheNewKeys()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (leakedId, leaked) = await CreatedAsync(browser, Body(read: ["vitals", "sleep"]));
        var (otherId, other) = await CreatedAsync(browser, Body(read: ["vitals"]));
        var (unrelatedId, _) = await CreatedAsync(browser, Body(read: ["body"]));

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, leakedId, "leaked")).StatusCode);

        var row = await RowAsync(host, userId, leakedId);
        Assert.True(row.RevokedForCause);
        Assert.Empty(await WrapsAsync(host, userId, leakedId));
        Assert.Equal([1, 2], (await WrapsAsync(host, userId, otherId)).Select(w => w.GroupEpoch!.Value).Order());
        Assert.Equal([1], (await WrapsAsync(host, userId, unrelatedId)).Select(w => w.GroupEpoch!.Value));
        await using (var context = host.Contexts.For(userId))
        {
            var newest = await context.GroupKeys.GroupBy(g => g.Group).Select(g => new { g.Key, Epoch = g.Max(k => k.GroupEpoch) }).ToListAsync();
            Assert.Equal(2, newest.Single(g => g.Key == TypeGroup.Vitals).Epoch);
            Assert.Equal(2, newest.Single(g => g.Key == TypeGroup.Sleep).Epoch);
            Assert.Equal(1, newest.Single(g => g.Key == TypeGroup.Body).Epoch);
        }

        Assert.Equal(["vitals"], await ReadableGroupsAsync(host, userId, otherId, other));
        Assert.Empty(await ReadableGroupsAsync(host, userId, leakedId, leaked));
        var kinds = await NoticeKindsAsync(browser);
        Assert.Equal(2, kinds.Count(k => k == "GroupRotated"));
        Assert.Single(kinds.Where(k => k == "CredentialRevoked"));
    }

    [PostgresFact]
    public async Task RoutineRevoke_ThenLeaked_RotatesOnEveryLeakedRevoke()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, Body(read: ["sleep"]));

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id, "leaked")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id, "leaked")).StatusCode);

        Assert.True((await RowAsync(host, userId, id)).RevokedForCause);
        Assert.Equal(2, (await NoticeKindsAsync(browser)).Count(k => k == "GroupRotated"));
        Assert.Equal(3, await NewestEpochAsync(host, userId, TypeGroup.Sleep));
    }

    [PostgresFact]
    public async Task LeakedMarkSetByADatabaseWriter_LeakedRevokeStillRotatesAndDeletesWraps()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, Body(read: ["vitals"]));
        await using (var context = host.Contexts.For(userId))
        {
            // The database allows the mark only on a revoked row, so the writer marks it revoked too, keeping its wraps.
            await context.ApiCredentials.Where(c => c.Id == id).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.RevokedAt, DateTimeOffset.UtcNow)
                .SetProperty(c => c.RevokedForCause, true)
                .SetProperty(c => c.AccessWrapNonce, (byte[]?)null)
                .SetProperty(c => c.AccessWrapCiphertext, (byte[]?)null)
                .SetProperty(c => c.SealedAccessKey, (byte[]?)null));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id, "leaked")).StatusCode);

        Assert.Equal(2, await NewestEpochAsync(host, userId, TypeGroup.Vitals));
        Assert.Empty(await WrapsAsync(host, userId, id));
    }

    // What someone who can write the database, but not read the instance key file, can do to the scopes.
    private static async Task SetScopesAsync(IdentityHost host, Guid userId, Guid id, string[] scopes)
    {
        await using var context = host.Contexts.For(userId);
        await context.ApiCredentials.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Scopes, scopes));
    }

    private static async Task<int> NewestEpochAsync(IdentityHost host, Guid userId, TypeGroup group)
    {
        await using var context = host.Contexts.For(userId);
        return await context.GroupKeys.Where(g => g.Group == group).MaxAsync(g => g.GroupEpoch);
    }
}
