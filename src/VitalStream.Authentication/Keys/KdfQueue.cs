// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Runs Argon2id work fairly: at most <see cref="Slots"/> jobs at once in the process, at most one job per account
/// waiting or running, and at most <see cref="WaitBudget"/> of waiting for a slot. One account holds at most one place
/// among the waiters, so it cannot crowd the others out; a flood needs many accounts, which the sign-up limits make
/// expensive. The semaphore releases waiters roughly in arrival order, but does not promise strict order.
/// </summary>
public sealed class KdfQueue(TimeSpan waitBudget) : IDisposable
{
    /// <summary>Two concurrent Argon2id runs of 128 MiB (256 MiB at the ceiling) fit a 1 GiB server.</summary>
    public const int Slots = 2;

    private readonly SemaphoreSlim slots = new(Slots, Slots);

    private readonly ConcurrentDictionary<Guid, byte> accounts = new();

    public KdfQueue()
        : this(TimeSpan.FromSeconds(10))
    {
    }

    public TimeSpan WaitBudget => waitBudget;

    /// <summary>
    /// Runs <paramref name="work"/> for <paramref name="accountId"/> on the thread pool once a slot is free. The account
    /// stays busy until the work has finished, even if the request was cancelled meanwhile.
    /// </summary>
    /// <typeparam name="T">The work's result.</typeparam>
    public async Task<(KdfQueueStatus Status, T? Result)> RunAsync<T>(Guid accountId, Func<T> work, CancellationToken cancellationToken)
    {
        if (!accounts.TryAdd(accountId, 0))
        {
            return (KdfQueueStatus.AccountBusy, default);
        }

        try
        {
            if (!await slots.WaitAsync(waitBudget, cancellationToken))
            {
                return (KdfQueueStatus.TimedOut, default);
            }

            try
            {
                return (KdfQueueStatus.Done, await Task.Run(work, CancellationToken.None));
            }
            finally
            {
                slots.Release();
            }
        }
        finally
        {
            accounts.TryRemove(accountId, out _);
        }
    }

    public void Dispose() => slots.Dispose();
}
