// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Devices;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// A database writer with an account of their own holds valid sessions and codes. Moved onto another account, given
/// another purpose or made younger, they fail the row tag and grant nothing.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class TokenSpliceTests
{
    [PostgresFact]
    public async Task OwnSessionMovedToAnotherAccount_SignsNobodyIn()
    {
        await using var host = IdentityHost.Start();
        var attackerId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        var victimId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, attackerId);
        await MoveSessionAsync(host, attackerId, victimId, browser);

        using var me = await browser.GetAsync("/auth/me");

        Assert.False(me.IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task OwnSessionMadeYounger_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        Assert.True((await browser.GetAsync("/auth/me")).IsSuccessStatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Sessions.ExecuteUpdateAsync(u => u.SetProperty(s => s.CreatedAt, s => s.CreatedAt.AddHours(1)));
        }

        Assert.False((await browser.GetAsync("/auth/me")).IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task OwnPairingCodeMovedToAnotherAccount_EnrollsNoPhoneThere()
    {
        await using var host = IdentityHost.Start();
        var (attackerId, browser, passphrase, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        var (victimId, _, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await AccountSetupFlows.UnlockAsync(host, attackerId, browser, passphrase);
        var code = (await browser.PostForJsonAsync("/account/devices/pairing")).GetProperty("code").GetString()!;
        await MoveTokenAsync(host, attackerId, row => row.UserId = victimId);

        using var phone = SyntheticPhone.Unenrolled(host);
        using var enrolled = await phone.EnrollAsync(code);

        Assert.Equal(HttpStatusCode.Forbidden, enrolled.StatusCode);
        await using var check = host.Contexts.For(victimId);
        Assert.Equal(0, await check.Devices.CountAsync());
    }

    [PostgresFact]
    public async Task OwnInviteTurnedIntoASetupToken_ClaimsNothing()
    {
        await using var host = IdentityHost.Start();

        // The host's issuer writes the instance's setup token in the background after start. Until its file is there it
        // may still insert or replace that row, which would race with the row arranged below.
        await host.SetupTokenAsync();
        var issuerId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        string code;
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            code = (await scope.ServiceProvider.GetRequiredService<Invites>().CreateAsync(issuerId, CancellationToken.None)).Code;
        }

        await using (var context = host.Contexts.For(null))
        {
            // There is at most one setup token row; the writer replaces the instance's own.
            await context.OneTimeTokens.IgnoreQueryFilters().Where(t => t.Purpose == TokenPurpose.Setup).ExecuteDeleteAsync();
        }

        await MoveTokenAsync(host, issuerId, row => (row.Purpose, row.UserId) = (TokenPurpose.Setup, null));
        var browser = host.NewBrowser();

        using var claim = await browser.PostAsync("/auth/claim", new { setupToken = code, name = "Synthetic Owner" });

        Assert.Equal(HttpStatusCode.BadRequest, claim.StatusCode);
    }

    // Copies the account's own session row to another account (the owner column cannot be updated in place).
    private static async Task MoveSessionAsync(IdentityHost host, Guid from, Guid to, Browser browser)
    {
        var hash = host.TokenHashes.Session(browser.Session!);
        await using var source = host.Contexts.For(from);
        var row = await source.Sessions.AsNoTracking().SingleAsync(s => s.IdHash == hash);
        await source.Sessions.Where(s => s.Id == row.Id).ExecuteDeleteAsync();
        await using var target = host.Contexts.For(to);
        row.UserId = to;
        target.Sessions.Add(row);
        await target.SaveChangesAsync();
    }

    // Replaces the account's one code row by a copy changed by <paramref name="change"/>, keeping its hash and tag.
    private static async Task MoveTokenAsync(IdentityHost host, Guid from, Action<OneTimeToken> change)
    {
        await using var context = host.Contexts.For(null);
        var tokens = context.OneTimeTokens.IgnoreQueryFilters().Where(t => t.UserId == from);
        var row = await tokens.AsNoTracking().SingleAsync();
        await tokens.ExecuteDeleteAsync();
        change(row);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO one_time_tokens (id_hash, purpose, user_id, expires_at, row_mac) VALUES ({row.IdHash}, {row.Purpose.ToString()}, {row.UserId}, {row.ExpiresAt}, {row.RowMac})");
    }
}
