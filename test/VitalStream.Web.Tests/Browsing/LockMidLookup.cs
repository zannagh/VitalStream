// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Core.Data;

namespace VitalStream.Web.Tests.Browsing;

/// <summary>
/// Runs an action, such as locking the session, once the database has answered a chosen read of the samples: after the
/// caller's first check of the lock, before it uses what it read.
/// </summary>
internal sealed class LockMidLookup : DbCommandInterceptor
{
    private Action? action;
    private int remaining;

    /// <summary>Whether the chosen read happened, so the action ran.</summary>
    public bool Ran { get; private set; }

    /// <summary>Runs <paramref name="then"/> after the <paramref name="read"/>th read of the samples from now (from 1).</summary>
    public void Arm(int read, Action then)
    {
        (remaining, action, Ran) = (read, then, false);
    }

    /// <summary>Gives the host's reading code contexts that report to this.</summary>
    public void Register(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Scoped(provider => new BoundContextFactory(
            new DbContextOptionsBuilder<VitalStreamDbContext>(provider.GetRequiredService<DbContextOptions<VitalStreamDbContext>>())
                .AddInterceptors(this)
                .Options)));

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (action is not null && command.CommandText.Contains("FROM samples", StringComparison.Ordinal) && --remaining == 0)
        {
            action();
            (action, Ran) = (null, true);
        }

        return ValueTask.FromResult(result);
    }
}
