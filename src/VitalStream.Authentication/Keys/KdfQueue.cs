// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Runs Argon2id work fairly: at most <see cref="Slots"/> jobs at once in the process, at most one job per account
/// waiting or running, and at most <see cref="WaitBudget"/> of waiting for a slot. Waiters are served strictly in
/// arrival order among those that may run: setup jobs (<see cref="KdfJob.Setup"/>) never hold more than
/// <see cref="SetupSlots"/>, so a flood of new accounts cannot keep existing ones from unlocking, and an unlock may pass
/// a setup that is waiting for the setup slot. One account holds at most one place in line.
/// </summary>
public sealed class KdfQueue(TimeSpan waitBudget)
{
    /// <summary>Two concurrent Argon2id runs of 128 MiB (256 MiB at the ceiling) fit a 1 GiB server.</summary>
    public const int Slots = 2;

    public const int SetupSlots = 1;

    private readonly Lock gate = new();

    private readonly LinkedList<(KdfJob Kind, TaskCompletionSource Granted)> waiters = [];

    private readonly HashSet<Guid> accounts = [];

    private int running;

    private int runningSetups;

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
    public async Task<(KdfQueueStatus Status, T? Result)> RunAsync<T>(
        Guid accountId,
        KdfJob kind,
        Func<T> work,
        CancellationToken cancellationToken)
    {
        LinkedListNode<(KdfJob Kind, TaskCompletionSource Granted)> place;
        lock (gate)
        {
            if (!accounts.Add(accountId))
            {
                return (KdfQueueStatus.AccountBusy, default);
            }

            place = waiters.AddLast((kind, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)));
            Grant();
        }

        try
        {
            if (!await WaitForSlotAsync(place, cancellationToken))
            {
                return (KdfQueueStatus.TimedOut, default);
            }

            try
            {
                return (KdfQueueStatus.Done, await Task.Run(work, CancellationToken.None));
            }
            finally
            {
                lock (gate)
                {
                    running--;
                    runningSetups -= kind == KdfJob.Setup ? 1 : 0;
                    Grant();
                }
            }
        }
        finally
        {
            lock (gate)
            {
                accounts.Remove(accountId);
            }
        }
    }

    /// <summary>True once the slot is granted; false, with the place given up, when the budget ran out first.</summary>
    private async Task<bool> WaitForSlotAsync(LinkedListNode<(KdfJob Kind, TaskCompletionSource Granted)> place, CancellationToken cancellationToken)
    {
        try
        {
            await place.Value.Granted.Task.WaitAsync(waitBudget, cancellationToken);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            lock (gate)
            {
                if (place.Value.Granted.Task.IsCompleted)
                {
                    return true;
                }

                waiters.Remove(place);
            }

            if (e is OperationCanceledException)
            {
                throw;
            }

            return false;
        }
    }

    // Called under the gate: hands free slots to waiters in arrival order, skipping setups while the setup slot is taken.
    private void Grant()
    {
        for (var node = waiters.First; node is not null && running < Slots;)
        {
            var next = node.Next;
            if (node.Value.Kind == KdfJob.Unlock || runningSetups < SetupSlots)
            {
                waiters.Remove(node);
                running++;
                runningSetups += node.Value.Kind == KdfJob.Setup ? 1 : 0;
                node.Value.Granted.SetResult();
            }

            node = next;
        }
    }
}
