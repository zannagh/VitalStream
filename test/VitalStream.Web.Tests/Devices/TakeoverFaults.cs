// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Core.Data;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Faults in the database work of one call (<see cref="RunAsync"/>), and of nothing else the host does meanwhile: its token
/// is cancelled at the nth command, or its first commit fails before or after it took effect.
/// </summary>
internal sealed class TakeoverFaults : DbTransactionInterceptor, IDbCommandInterceptor
{
    private readonly AsyncLocal<Call?> current = new();

    public IdentityHost StartHost() => IdentityHost.Start(services =>
        services.Replace(ServiceDescriptor.Scoped(provider => new BoundContextFactory(
            new DbContextOptionsBuilder<VitalStreamDbContext>(provider.GetRequiredService<DbContextOptions<VitalStreamDbContext>>())
                .AddInterceptors(this).Options))));

    /// <summary>Runs the call with its fault; its exception, or null when it answered.</summary>
    public async Task<Exception?> RunAsync(CommitFault fault, int cancelAtCommand, Func<CancellationToken, Task> call)
    {
        using var source = new CancellationTokenSource();
        current.Value = new Call(source) { Fault = fault, CancelAt = cancelAtCommand };
        try
        {
            await call(source.Token);
            return null;
        }
        catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException)
        {
            return exception;
        }
        finally
        {
            current.Value = null;
        }
    }

    public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count();
        return new(result);
    }

    public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Count();
        return new(result);
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (current.Value is { Fault: CommitFault.Before } call)
        {
            call.Fault = CommitFault.None;
            throw new InvalidOperationException("The commit failed.");
        }

        return new(result);
    }

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (current.Value is { Fault: CommitFault.After or CommitFault.Crash } call)
        {
            call.Down = call.Fault == CommitFault.Crash;
            call.Fault = CommitFault.None;
            throw new InvalidOperationException("The commit's answer was lost.");
        }

        return Task.CompletedTask;
    }

    private void Count()
    {
        if (current.Value is not { } call)
        {
            return;
        }

        if (call.Down)
        {
            throw new InvalidOperationException("The server is gone.");
        }

        if (++call.Commands == call.CancelAt)
        {
            call.Source.Cancel();
        }
    }

    private sealed class Call(CancellationTokenSource source)
    {
        public CancellationTokenSource Source { get; } = source;

        public CommitFault Fault { get; set; }

        public int CancelAt { get; init; }

        public int Commands { get; set; }

        public bool Down { get; set; }
    }
}
