// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Someone who can write the database but does not hold the pepper cannot mint a pairing code or a session: rows stored
/// under the plain hash of a token they chose match nothing, so no phone of theirs is enrolled or granted.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PlantedTokenTests
{
    [PostgresFact]
    public async Task PlantedPairingRow_EnrollsNoPhone_AndGrantsNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var code = SecretTokens.New(16);
        await using (var context = host.Contexts.For(userId))
        {
            context.OneTimeTokens.Add(new OneTimeToken
            {
                IdHash = SHA256.HashData(Encoding.UTF8.GetBytes(code)),
                Purpose = TokenPurpose.Pairing,
                UserId = userId,
                ExpiresAt = host.Clock.Now.AddMinutes(10),
            });
            await context.SaveChangesAsync();
        }

        using var attacker = SyntheticPhone.Unenrolled(host);
        using var enrolled = await attacker.EnrollAsync(code);

        Assert.Equal(HttpStatusCode.Forbidden, enrolled.StatusCode);
        await AssertOnlyGrantAsync(host, userId, phone.DeviceId);
    }

    [PostgresFact]
    public async Task PlantedSessionRow_SignsNobodyIn_AndCannotIssueAPairingCode()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var token = SecretTokens.New(SessionPolicy.TokenBytes);
        await using (var context = host.Contexts.For(userId))
        {
            context.Sessions.Add(new Session
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                IdHash = SHA256.HashData(Encoding.UTF8.GetBytes(token)),
                CreatedAt = host.Clock.Now,
                LastSeenAt = host.Clock.Now,
                ExpiresAt = host.Clock.Now + SessionPolicy.Lifetime,
            });
            await context.SaveChangesAsync();
        }

        var browser = host.NewBrowser();
        browser.Session = token;
        using var pairing = await browser.PostAsync("/account/devices/pairing");
        using var credentials = await browser.GetAsync("/account/credentials");

        Assert.False(pairing.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, credentials.StatusCode);
        await AssertOnlyGrantAsync(host, userId, phone.DeviceId);
        await using var check = host.Contexts.For(userId);
        Assert.Equal(0, await check.OneTimeTokens.CountAsync(t => t.Purpose == TokenPurpose.Pairing && t.UsedAt == null));
    }

    private static async Task AssertOnlyGrantAsync(IdentityHost host, Guid userId, Guid deviceId)
    {
        var grants = new DeviceGrants(Microsoft.Extensions.Options.Options.Create(new Authentication.Keys.InstanceKeyOptions { DeviceGrantFile = host.DeviceGrantFile }), TimeProvider.System);
        await using var context = host.Contexts.For(userId);
        var devices = await context.Devices.AsNoTracking().ToListAsync();
        Assert.Equal([deviceId], devices.Select(d => d.Id));
        Assert.All(devices, d => Assert.True(grants.Allows(d)));
    }
}
