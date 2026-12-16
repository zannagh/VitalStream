// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A column nobody can read takes that one key out; the list and every revocation still work.</summary>
[Trait("Db", "Postgres")]
public sealed class MalformedRowTests
{
    [PostgresTheory]
    [InlineData("created_at", "99999-01-01 00:00:00+00")]
    [InlineData("expires_at", "99999-01-01 00:00:00+00")]
    [InlineData("last_used_at", "99999-01-01 00:00:00+00")]
    [InlineData("muted_at", "99999-01-01 00:00:00+00")]
    [InlineData("created_at", "0044-03-15 00:00:00+00 BC")]
    [InlineData("known_networks", "{{a,b},{c,d}}")]
    [InlineData("scopes", "{{a,b},{c,d}}")]
    public async Task AColumnNobodyCanRead_StopsNoListOrRevocation(string column, string value)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await CredentialFlows.AccountAsync(host);
        var (api, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["sleep"]));
        var (other, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["activity"]));
        Guid[] bad = [api];

        await DamageAsync(host, userId, column, value, bad);
        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, other)).StatusCode);

        await DamageAsync(host, userId, column, value, bad);
        var listed = (await CredentialFlows.ListedAsync(browser)).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == api);
        Assert.True(listed.GetProperty("tampered").GetBoolean());

        await DamageAsync(host, userId, column, value, bad);
        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, api)).StatusCode);
        var revoked = (await CredentialFlows.ListedAsync(browser)).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == api);
        Assert.NotEqual(JsonValueKind.Null, revoked.GetProperty("revokedAt").ValueKind);
    }

    private static async Task DamageAsync(IdentityHost host, Guid userId, string column, string value, Guid[] ids)
    {
        var type = value.StartsWith('{') ? "text[]" : "timestamptz";
        await using var context = host.Contexts.For(userId);
        var sql = "UPDATE api_credentials SET " + column + " = CAST({0} AS " + type + ") WHERE id = ANY({1})";
#pragma warning disable EF1002, EF1003 // The names are this test's own.
        var changed = await context.Database.ExecuteSqlRawAsync(sql, value, ids);
#pragma warning restore EF1002, EF1003
        Assert.Equal(ids.Length, changed);
    }
}
