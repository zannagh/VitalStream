// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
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
        Assert.Equal(SecretTokens.Hash(token), row.IdHash);
        Assert.Null(row.UserId);
        Assert.Null(row.UsedAt);
        Assert.Equal(host.Clock.Now + SetupTokens.Lifetime, row.ExpiresAt, TimeSpan.FromSeconds(1));

        // The log names the file, never the token.
        Assert.Contains(host.TokenFile, host.Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(token, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task IssuingAgain_ReplacesTheSetupToken()
    {
        await using var host = IdentityHost.Start();
        var first = await host.SetupTokenAsync();
        var tokens = new SetupTokens(host.Contexts, host.Clock);

        var second = await tokens.IssueIfUnclaimedAsync(CancellationToken.None);

        var row = Assert.Single(await SetupRowsAsync(host));
        Assert.NotEqual(first, second);
        Assert.Equal(SecretTokens.Hash(second!), row.IdHash);
    }

    [PostgresFact]
    public async Task ClaimedInstance_GetsNoSetupToken_AndLosesAnyLeftOver()
    {
        await using var host = IdentityHost.Start();
        await host.SetupTokenAsync();
        await IdentityFlows.SeedAccountAsync(host.Contexts, isOwner: true);
        var tokens = new SetupTokens(host.Contexts, host.Clock);

        var issued = await tokens.IssueIfUnclaimedAsync(CancellationToken.None);

        Assert.Null(issued);
        Assert.Empty(await SetupRowsAsync(host));
    }

    private static async Task<List<OneTimeToken>> SetupRowsAsync(IdentityHost host)
    {
        await using var context = host.Contexts.For(null);
        return await context.OneTimeTokens.IgnoreQueryFilters().Where(t => t.Purpose == TokenPurpose.Setup).ToListAsync();
    }
}
