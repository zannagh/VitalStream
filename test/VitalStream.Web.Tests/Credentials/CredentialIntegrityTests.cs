// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// The credential row is trusted only with the server's integrity tag, keyed outside the database: someone who can
/// write the database cannot mint a credential, revive a revoked one, extend it or widen it. Credentials a full key
/// change left behind are stale: refused, listed as stale, and the owner is told.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class CredentialIntegrityTests
{
    [PostgresFact]
    public async Task ExtendedExpiry_WidenedScopes_OrChangedKeyEpoch_AreRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (extended, extendedText) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (widened, widenedText) = await CreatedAsync(browser, Body(read: ["sleep"]));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, extendedText));

        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == extended)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.ExpiresAt, c => c.ExpiresAt.AddDays(300)));
            await context.ApiCredentials.Where(c => c.Id == widened)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Scopes, new[] { "read:sleep", "write:activity" }));
        }

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, extendedText));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, widenedText));
    }

    [PostgresFact]
    public async Task RevokedCredentialRevivedInTheDatabase_IsRefused_AndAReplayedOldRowReadsNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var before = await RowAsync(host, userId, id);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);

        await using (var context = host.Contexts.For(userId))
        {
            // Back to the row as it was before the revoke, as from an older backup, except the deleted key material.
            await context.ApiCredentials.Where(c => c.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedAt, (DateTimeOffset?)null));
            Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, credential));
            await context.ApiCredentials.Where(c => c.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.RowMac, before.RowMac));
        }

        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, credential));
        Assert.Empty(await ReadableGroupsAsync(host, userId, id, credential));
    }

    [PostgresFact]
    public async Task CredentialMintedInTheDatabase_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _) = await UnlockedAccountAsync(host);
        var id = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(ApiCredentialToken.SecretBytes);
        await using (var context = host.Contexts.For(userId))
        {
            context.ApiCredentials.Add(new ApiCredential
            {
                Id = id, UserId = userId, Name = "minted", Verifier = CredentialWraps.ComputeVerifier(secret, id),
                Scopes = ["read:vitals"], KeyEpoch = 1, CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
                RowMac = RandomNumberGenerator.GetBytes(32),
            });
            await context.SaveChangesAsync();
        }

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, ApiCredentialToken.Format(id, secret)));
    }

    [PostgresFact]
    public async Task FullKeyRotation_LeavesCredentialsStale_RefusedListedAndNoticed()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["sleep"]));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, credential));

        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) })).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, credential));
        var listed = (await ListedAsync(browser)).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == id);
        Assert.True(listed.GetProperty("stale").GetBoolean());
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "CredentialsStale"));
    }

    [PostgresFact]
    public async Task FullKeyRotation_WithoutLiveCredentials_RaisesNoStaleNotice()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, Body(read: ["sleep"]));
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);

        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) })).StatusCode);

        Assert.DoesNotContain("CredentialsStale", await NoticeKindsAsync(browser));
        var listed = (await ListedAsync(browser)).EnumerateArray().Single();
        Assert.Equal(JsonValueKind.False, listed.GetProperty("stale").ValueKind);
    }
}
