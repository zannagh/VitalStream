// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>A revoked credential's rows put back from a backup authenticate nothing: the revocation is anchored outside Postgres.</summary>
[Trait("Db", "Postgres")]
public sealed class CredentialRevocationAnchorTests
{
    [PostgresFact]
    public async Task ARevokedCredentialsRows_PutBackFromABackup_AreStillRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var backup = await RowAsync(host, userId, id);
        var backedUpWraps = await WrapsAsync(host, userId, id);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);

        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == id).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.RevokedAt, (DateTimeOffset?)null)
                .SetProperty(c => c.AccessWrapNonce, backup.AccessWrapNonce)
                .SetProperty(c => c.AccessWrapCiphertext, backup.AccessWrapCiphertext)
                .SetProperty(c => c.SealedAccessKey, backup.SealedAccessKey)
                .SetProperty(c => c.RowMac, backup.RowMac));
            context.KeyWraps.AddRange(backedUpWraps.Select(w => new KeyWrap
            {
                Id = w.Id, UserId = w.UserId, Kind = w.Kind, Group = w.Group, GroupEpoch = w.GroupEpoch, CredentialId = w.CredentialId,
                KeyEpoch = w.KeyEpoch, Kdf = w.Kdf, Nonce = w.Nonce, Ciphertext = w.Ciphertext,
            }));
            await context.SaveChangesAsync();
        }

        Assert.Null((await RowAsync(host, userId, id)).RevokedAt);
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
    }

    [PostgresFact]
    public async Task ATamperedExpiry_DoesNotMakeTheRevocationForgotten_WhenTheOriginalRowComesBack()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var original = await RowAsync(host, userId, id);
        var wraps = await WrapsAsync(host, userId, id);
        await using (var context = host.Contexts.For(userId))
        {
            // A database writer sets the expiry in the past (the row's tag fails), hoping the revocation is forgotten.
            await context.ApiCredentials.Where(c => c.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.ExpiresAt, host.Clock.GetUtcNow().AddDays(-1)));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, id)).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == id).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.RevokedAt, (DateTimeOffset?)null)
                .SetProperty(c => c.ExpiresAt, original.ExpiresAt)
                .SetProperty(c => c.AccessWrapNonce, original.AccessWrapNonce)
                .SetProperty(c => c.AccessWrapCiphertext, original.AccessWrapCiphertext)
                .SetProperty(c => c.SealedAccessKey, original.SealedAccessKey)
                .SetProperty(c => c.RowMac, original.RowMac));
            context.KeyWraps.AddRange(wraps.Select(w => new KeyWrap
            {
                Id = w.Id, UserId = w.UserId, Kind = w.Kind, Group = w.Group, GroupEpoch = w.GroupEpoch, CredentialId = w.CredentialId,
                KeyEpoch = w.KeyEpoch, Kdf = w.Kdf, Nonce = w.Nonce, Ciphertext = w.Ciphertext,
            }));
            await context.SaveChangesAsync();
        }

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
    }

    [PostgresFact]
    public async Task AUsersRowPutBackWithAnOlderKeyEpoch_DoesNotReviveStoppedCredentials()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (_, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var code = await KeyRotationTests.StartAsync(browser, "/account/keys/rotate", new { passphrase = KeyLifecycleTests.NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = AccountSetupFlows.LastGroup(code) })).StatusCode);
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));

        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyEpoch, 1));
        }

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
    }

    [PostgresFact]
    public async Task IfTheAnchorCannotBeWritten_NothingIsRevoked()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        File.Delete(host.AnchorFile);
        Directory.CreateDirectory(host.AnchorFile);

        var revoked = await RevokeAsync(browser, id);

        Assert.NotEqual(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Null((await RowAsync(host, userId, id)).RevokedAt);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));
    }

    [PostgresFact]
    public async Task WithTheAnchorMarkedLost_NoCredentialAuthenticates()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (_, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));

        await File.WriteAllTextAsync(host.AnchorFile + ".lost", "lost");

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
    }

    [PostgresFact]
    public async Task OtherAccountsCredentials_AreUnaffected_ByARevocation()
    {
        await using var host = IdentityHost.Start();
        var (_, alice, _) = await UnlockedAccountAsync(host);
        var (_, bob, _) = await UnlockedAccountAsync(host);
        var (aliceId, _) = await CreatedAsync(alice, Body(read: ["sleep"]));
        var (_, bobSecret) = await CreatedAsync(bob, Body(read: ["sleep"]));

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(alice, aliceId)).StatusCode);

        Assert.Contains(aliceId.ToString(), await File.ReadAllTextAsync(host.AnchorFile), StringComparison.Ordinal);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, bobSecret));
    }

    [Fact]
    public void ARevocation_IsForgottenOnceTheCredentialExpired_WithTheNextWrite()
    {
        var file = Path.Combine(Path.GetTempPath(), "vs-anchor-" + Guid.NewGuid().ToString("N") + ".json");
        var clock = new TestClock();
        var anchors = new ManifestAnchors(Options.Create(new InstanceKeyOptions { AnchorFile = file }), clock);
        var user = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        try
        {
            anchors.RevokeCredential(user, first, clock.Now.AddDays(1), clock.Now);
            Assert.True(anchors.IsCredentialRevoked(user, first));
            Assert.False(anchors.IsCredentialRevoked(Guid.NewGuid(), first));

            clock.Advance(TimeSpan.FromDays(2));
            Assert.False(anchors.IsCredentialRevoked(user, first));
            anchors.RevokeCredential(user, second, clock.Now.AddDays(30), clock.Now);

            Assert.DoesNotContain(first.ToString(), File.ReadAllText(file), StringComparison.Ordinal);
            Assert.True(anchors.IsCredentialRevoked(user, second));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
