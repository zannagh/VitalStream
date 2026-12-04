// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>A key whose row nobody can read is no valid key; its request is refused, not failed.</summary>
[Trait("Db", "Postgres")]
public sealed class UnreadableKeyTests
{
    [PostgresTheory]
    [InlineData("created_at", "99999-01-01 00:00:00+00")]
    [InlineData("expires_at", "99999-01-01 00:00:00+00")]
    [InlineData("expires_at", "0044-03-15 00:00:00+00 BC")]
    [InlineData("last_used_at", "99999-01-01 00:00:00+00")]
    [InlineData("muted_at", "99999-01-01 00:00:00+00")]
    [InlineData("revoked_at", "99999-01-01 00:00:00+00")]
    [InlineData("scopes", "{NULL}")]
    [InlineData("scopes", "{{a,b},{c,d}}")]
    [InlineData("known_networks", "{{a,b},{c,d}}")]
    public async Task IsAnsweredAsAnInvalidKey(string column, string value)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, key) = await CredentialFlows.CreatedAsync(browser);
        using var consumer = new SyntheticConsumer(host, key);
        await DamageAsync(host, userId, id, column, value);

        using var answer = await consumer.MeAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        Assert.DoesNotContain(key[^20..], host.Logs.Text, StringComparison.Ordinal);
    }

    /// <summary>The operator is told, but not by someone who knows only the key's id, and not past the failure limit.</summary>
    [PostgresFact]
    public async Task ItIsLogged_OnlyForItsOwnSecret_WithinTheFailureLimit()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, key) = await CredentialFlows.CreatedAsync(browser);
        using var consumer = new SyntheticConsumer(host, key[..^43] + new string('A', 43));
        await DamageAsync(host, userId, id, "created_at", "99999-01-01 00:00:00+00");
        var line = $"\"KeyId\":\"{id}\"";

        using (var guessed = await consumer.MeAsync())
        {
            Assert.Equal(HttpStatusCode.Unauthorized, guessed.StatusCode);
        }

        Assert.DoesNotContain(line, host.Logs.Text, StringComparison.Ordinal);
        consumer.Credential = key;
        for (var i = 0; i < IdentityLimiters.CredentialFailuresPerWindow + 5; i++)
        {
            using var answer = await consumer.MeAsync();
        }

        // The guess above took one place of the limit.
        Assert.Equal(IdentityLimiters.CredentialFailuresPerWindow - 1, host.Logs.Text.Split(line).Length - 1);
    }

    /// <summary>The row can be damaged between the check of the secret and the note of the use.</summary>
    [PostgresTheory]
    [InlineData("created_at", "99999-01-01 00:00:00+00")]
    [InlineData("scopes", "{{a,b},{c,d}}")]
    public async Task ItsUseIsNotNoted(string column, string value)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, _) = await CredentialFlows.CreatedAsync(browser);
        var seen = await CredentialFlows.RowAsync(host, userId, id);
        await DamageAsync(host, userId, id, column, value);

        await using var scope = host.Factory.Services.CreateAsyncScope();
        var usage = scope.ServiceProvider.GetRequiredService<CredentialUsage>();

        Assert.False(await usage.RecordAsync(seen, "192.0.2.0/24", CancellationToken.None));
        Assert.Contains($"\"KeyId\":\"{id}\"", host.Logs.Text, StringComparison.Ordinal);
    }

    private static async Task DamageAsync(IdentityHost host, Guid userId, Guid id, string column, string value)
    {
        var type = value.StartsWith('{') ? "text[]" : "timestamptz";
        await using var context = host.Contexts.For(userId);
        var sql = "UPDATE api_credentials SET " + column + " = CAST({0} AS " + type + ") WHERE id = {1}";
#pragma warning disable EF1002, EF1003 // The names are this test's own.
        Assert.Equal(1, await context.Database.ExecuteSqlRawAsync(sql, value, id));
#pragma warning restore EF1002, EF1003
    }
}
