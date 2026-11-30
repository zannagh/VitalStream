// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// Every <see cref="Interval"/>: removes write grants whose credential row is missing, revoked, expired, of an older
/// key epoch than its account, or fails its integrity tag. Grants younger than <see cref="Settle"/> are left alone,
/// since a grant is recorded before its row commits. The grant file only ever shrinks here; nothing in the database can
/// add to it.
/// </summary>
public sealed partial class WriteGrantSweep(
    WriteGrants grants,
    CredentialIntegrity integrity,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<WriteGrantSweep> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Writes.WriteGrantSweep";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(10);

    public async Task SweepOnceAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var due = grants.GrantedBefore(now - Settle);
        if (due.Count == 0)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        var ids = due.Select(d => d.CredentialId).ToList();
        var rows = await context.ApiCredentials.IgnoreQueryFilters().AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new
            {
                Credential = c,
                AccountEpoch = context.Users.IgnoreQueryFilters().Where(u => u.Id == c.UserId).Select(u => (int?)u.KeyEpoch).FirstOrDefault(),
            })
            .ToDictionaryAsync(r => r.Credential.Id, cancellationToken);
        foreach (var (credentialId, userId) in due)
        {
            var live = rows.TryGetValue(credentialId, out var row)
                && row.Credential.UserId == userId
                && row.Credential.RevokedAt is null
                && row.Credential.ExpiresAt > now
                && row.AccountEpoch == row.Credential.KeyEpoch
                && integrity.Verify(row.Credential);
            if (!live)
            {
                grants.Withdraw(credentialId, userId);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, time, stoppingToken);
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Sweeping the write grants failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
