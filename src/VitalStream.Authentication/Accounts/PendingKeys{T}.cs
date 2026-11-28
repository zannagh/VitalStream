// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// New keys waiting for their recovery code to be confirmed, one change per account, held in this process for
/// <see cref="Lifetime"/>, and never longer than the session that started it. A change belongs to that session: only it
/// can replace it with a newer one or confirm it, so another signed-in session of the account (a synced passkey
/// elsewhere, say) can neither swap in its own passphrase nor take over the confirmation. After
/// <see cref="MaxConfirmations"/> wrong answers the change is dropped and has to start again with a new code. Nothing
/// here is persisted, so a restart drops changes in progress.
/// </summary>
/// <typeparam name="T">The kind of key change.</typeparam>
public abstract class PendingKeys<T>(TimeProvider time) : IDisposable
    where T : class, IPendingKeys
{
    public const int MaxConfirmations = 5;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly Dictionary<Guid, Pending<T>> pending = [];

    /// <summary>
    /// The other session of the account that holds a key change in progress, or null (checked before any Argon2id work). The
    /// caller drops it with <see cref="DropSession"/> if that session no longer exists: a change never outlives its session.
    /// </summary>
    public Guid? OtherHolder(Guid userId, Guid sessionId)
    {
        lock (pending)
        {
            SweepLocked();
            return pending.TryGetValue(userId, out var entry) && entry.SessionId != sessionId ? entry.SessionId : null;
        }
    }

    /// <summary>Drops and disposes the change held by <paramref name="sessionId"/>, if any: on sign-out, revocation, or when that session is gone.</summary>
    public void DropSession(Guid sessionId)
    {
        lock (pending)
        {
            foreach (var (userId, entry) in pending.Where(p => p.Value.SessionId == sessionId).ToList())
            {
                pending.Remove(userId);
                entry.Keys.Dispose();
            }
        }
    }

    /// <summary>
    /// Holds <paramref name="setup"/> for the session, replacing an earlier change of the same session. False, with the
    /// setup disposed, when another session of the account holds one.
    /// </summary>
    public bool TryAdd(Guid sessionId, T setup)
    {
        lock (pending)
        {
            SweepLocked();
            if (pending.TryGetValue(setup.UserId, out var old))
            {
                if (old.SessionId != sessionId)
                {
                    setup.Dispose();
                    return false;
                }

                old.Keys.Dispose();
            }

            pending[setup.UserId] = new Pending<T>(sessionId, setup, time.GetUtcNow());
            return true;
        }
    }

    /// <summary>
    /// Checks the typed last group for the session's change. On a match it is handed over (removed, so only one
    /// caller saves it) and the caller disposes it; otherwise null, and <paramref name="dropped"/> says whether this
    /// session has nothing pending any more.
    /// </summary>
    public Pending<T>? Confirm(Guid sessionId, Guid userId, string? lastGroup, out bool dropped)
    {
        lock (pending)
        {
            SweepLocked();
            dropped = true;
            if (!pending.TryGetValue(userId, out var entry) || entry.SessionId != sessionId)
            {
                return null;
            }

            if (entry.Keys.ConfirmLastGroup(lastGroup))
            {
                pending.Remove(userId);
                return entry;
            }

            dropped = entry.Keys.FailedConfirmations >= MaxConfirmations;
            if (dropped)
            {
                pending.Remove(userId);
                entry.Keys.Dispose();
            }

            return null;
        }
    }

    /// <summary>Drops and disposes changes older than <see cref="Lifetime"/>.</summary>
    public void Sweep()
    {
        lock (pending)
        {
            SweepLocked();
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        lock (pending)
        {
            foreach (var entry in pending.Values)
            {
                entry.Keys.Dispose();
            }

            pending.Clear();
        }
    }

    private void SweepLocked()
    {
        var now = time.GetUtcNow();
        foreach (var (userId, entry) in pending.Where(p => now - p.Value.CreatedAt >= Lifetime).ToList())
        {
            pending.Remove(userId);
            entry.Keys.Dispose();
        }
    }
}
