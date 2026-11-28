// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Account setups waiting for the recovery code to be confirmed, one per account, held in this process for
/// <see cref="Lifetime"/>, and never longer than the session that started it. A setup belongs to that session: only it
/// can replace it with a newer one or confirm it, so another signed-in session of the account (a synced passkey elsewhere, say) can neither
/// swap in its own passphrase nor take over the confirmation. After <see cref="MaxConfirmations"/> wrong answers the
/// setup is dropped and has to start again with a new code. Nothing here is persisted, so a restart drops setups in
/// progress.
/// </summary>
public sealed class PendingSetups(TimeProvider time) : IDisposable
{
    public const int MaxConfirmations = 5;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>How fresh the passkey sign-in of a session must be to start setup.</summary>
    public static readonly TimeSpan RecentSignIn = TimeSpan.FromMinutes(10);

    private readonly Dictionary<Guid, PendingSetup> pending = [];

    /// <summary>
    /// The other session of the account that holds a setup in progress, or null (checked before any Argon2id work). The
    /// caller drops it with <see cref="DropSession"/> if that session no longer exists: a setup never outlives its session.
    /// </summary>
    public Guid? OtherHolder(Guid userId, Guid sessionId)
    {
        lock (pending)
        {
            SweepLocked();
            return pending.TryGetValue(userId, out var entry) && entry.SessionId != sessionId ? entry.SessionId : null;
        }
    }

    /// <summary>Drops and disposes the setup held by <paramref name="sessionId"/>, if any: on sign-out, revocation, or when that session is gone.</summary>
    public void DropSession(Guid sessionId)
    {
        lock (pending)
        {
            foreach (var (userId, entry) in pending.Where(p => p.Value.SessionId == sessionId).ToList())
            {
                pending.Remove(userId);
                entry.Setup.Dispose();
            }
        }
    }

    /// <summary>
    /// Holds <paramref name="setup"/> for the session, replacing an earlier setup of the same session. False, with the
    /// setup disposed, when another session of the account holds one.
    /// </summary>
    public bool TryAdd(Guid sessionId, PreparedSetup setup, string name, string consentVersion)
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

                old.Setup.Dispose();
            }

            pending[setup.UserId] = new PendingSetup(sessionId, setup, name, consentVersion, time.GetUtcNow());
            return true;
        }
    }

    /// <summary>
    /// Checks the typed last group for the session's setup. On a match the setup is handed over (removed, so only one
    /// caller saves it) and the caller disposes it; otherwise null, and <paramref name="dropped"/> says whether this
    /// session has nothing pending any more.
    /// </summary>
    public PendingSetup? Confirm(Guid sessionId, Guid userId, string? lastGroup, out bool dropped)
    {
        lock (pending)
        {
            SweepLocked();
            dropped = true;
            if (!pending.TryGetValue(userId, out var entry) || entry.SessionId != sessionId)
            {
                return null;
            }

            if (entry.Setup.ConfirmLastGroup(lastGroup))
            {
                pending.Remove(userId);
                return entry;
            }

            dropped = entry.Setup.FailedConfirmations >= MaxConfirmations;
            if (dropped)
            {
                pending.Remove(userId);
                entry.Setup.Dispose();
            }

            return null;
        }
    }

    /// <summary>Drops and disposes setups older than <see cref="Lifetime"/>.</summary>
    public void Sweep()
    {
        lock (pending)
        {
            SweepLocked();
        }
    }

    public void Dispose()
    {
        lock (pending)
        {
            foreach (var entry in pending.Values)
            {
                entry.Setup.Dispose();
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
            entry.Setup.Dispose();
        }
    }
}
