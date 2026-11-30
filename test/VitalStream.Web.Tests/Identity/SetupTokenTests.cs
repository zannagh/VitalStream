// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class SetupTokenTests
{
    [PostgresFact]
    public async Task UnclaimedInstance_WritesOneHashedSetupToken_ForTheServiceUserOnly()
    {
        await using var host = IdentityHost.Start();

        var token = await host.SetupTokenAsync();

        Assert.True(SecretTokens.IsPlausible(token));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(host.TokenFile));
        }

        var row = Assert.Single(await SetupRowsAsync(host));
        Assert.Equal(host.TokenHashes.Code(token), row.IdHash);
        Assert.Null(row.UserId);
        Assert.Null(row.UsedAt);
        Assert.Equal(host.Clock.Now + SetupTokens.Lifetime, row.ExpiresAt, TimeSpan.FromSeconds(1));

        // The log names the file, never the token.
        Assert.Contains(host.TokenFile, host.Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(token, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task LiveToken_IsKept_AndAnExpiredOneIsReplaced()
    {
        await using var host = IdentityHost.Start();
        var first = await host.SetupTokenAsync();
        var issuer = Issuer(host);

        await issuer.RunOnceAsync(replaceLive: false, CancellationToken.None);
        var kept = await File.ReadAllTextAsync(host.TokenFile);
        host.Clock.Advance(SetupTokens.Lifetime);
        await issuer.RunOnceAsync(replaceLive: false, CancellationToken.None);
        var replaced = (await File.ReadAllTextAsync(host.TokenFile)).Trim();

        Assert.Equal(first, kept.Trim());
        Assert.NotEqual(first, replaced);
        Assert.Equal(host.TokenHashes.Code(replaced), Assert.Single(await SetupRowsAsync(host)).IdHash);
    }

    [PostgresFact]
    public async Task TokenWhoseFileCouldNotBeWritten_IsReplacedOnTheNextRound()
    {
        await using var host = IdentityHost.Start();
        await host.SetupTokenAsync();
        var issuer = Issuer(host);
        File.Delete(host.TokenFile);
        Directory.CreateDirectory(host.TokenFile);
        host.Clock.Advance(SetupTokens.Lifetime);

        await Assert.ThrowsAnyAsync<SystemException>(() => issuer.RunOnceAsync(replaceLive: false, CancellationToken.None));
        Directory.Delete(host.TokenFile);
        await issuer.RunOnceAsync(replaceLive: false, CancellationToken.None);

        var token = (await File.ReadAllTextAsync(host.TokenFile)).Trim();
        Assert.Equal(host.TokenHashes.Code(token), Assert.Single(await SetupRowsAsync(host)).IdHash);
    }

    [PostgresFact]
    public async Task IssuingAtStart_ReplacesALiveSetupToken()
    {
        await using var host = IdentityHost.Start();
        var first = await host.SetupTokenAsync();
        var tokens = new SetupTokens(host.Contexts, host.TokenHashes, host.Factory.Services.GetRequiredService<OneTimeTokenIntegrity>(), host.Clock);

        var second = await tokens.IssueIfUnclaimedAsync(replaceLive: true, CancellationToken.None);

        var row = Assert.Single(await SetupRowsAsync(host));
        Assert.NotEqual(first, second.Token);
        Assert.Equal(host.TokenHashes.Code(second.Token!), row.IdHash);
    }

    [PostgresFact]
    public async Task ClaimedInstance_GetsNoSetupToken_AndLosesTheRowAndTheFile()
    {
        await using var host = IdentityHost.Start();
        await host.SetupTokenAsync();
        await IdentityFlows.SeedAccountAsync(host.Contexts, isOwner: true);

        var done = await Issuer(host).RunOnceAsync(replaceLive: false, CancellationToken.None);

        Assert.True(done);
        Assert.False(File.Exists(host.TokenFile));
        Assert.Empty(await SetupRowsAsync(host));
    }

    private static SetupTokenIssuer Issuer(IdentityHost host)
    {
        return host.Factory.Services.GetServices<IHostedService>().OfType<SetupTokenIssuer>().Single();
    }

    private static async Task<List<OneTimeToken>> SetupRowsAsync(IdentityHost host)
    {
        await using var context = host.Contexts.For(null);
        return await context.OneTimeTokens.IgnoreQueryFilters().Where(t => t.Purpose == TokenPurpose.Setup).ToListAsync();
    }
}
