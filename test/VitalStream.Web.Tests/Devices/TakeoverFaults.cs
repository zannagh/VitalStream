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

    /// <summary>Gets or sets what happens once right before the next call's first commit.</summary>
    public Func<Task>? Committing { get; set; }

    /// <summary>Gets or sets what happens once right after it, before the call hears of it.</summary>
    public Func<Task>? Committed { get; set; }

    /// <summary>Gets or sets what happens once right before the next call's second command.</summary>
    public Func<Task>? BeforeSecondCommand { get; set; }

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
        catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return exception;
        }
        finally
        {
            current.Value = null;
        }
    }

    public async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count();
        if (current.Value is { Commands: 2 } && BeforeSecondCommand is { } act)
        {
            BeforeSecondCommand = null;
            await act();
        }

        return result;
    }

    public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Count();
        return new(result);
    }

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (current.Value is { Fault: CommitFault.Before or CommitFault.Unanswered } call)
        {
            call.Down = call.Fault == CommitFault.Unanswered;
            call.Fault = CommitFault.None;
            throw new InvalidOperationException("The commit failed.");
        }

        if (current.Value is not null && Committing is { } act)
        {
            Committing = null;
            await act();
        }

        return result;
    }

    public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (current.Value is { Fault: CommitFault.After or CommitFault.Crash } call)
        {
            call.Down = call.Fault == CommitFault.Crash;
            call.Fault = CommitFault.None;
            throw new InvalidOperationException("The commit's answer was lost.");
        }

        if (current.Value is not null && Committed is { } act)
        {
            Committed = null;
            await act();
        }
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
