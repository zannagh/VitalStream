// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The API credentials that may queue writes, kept in a file outside Postgres
/// (<see cref="InstanceKeyOptions.WriteGrantFile"/>): credential id to account and when it was recorded. A credential
/// with a write scope is recorded before its row commits; it is removed first thing when it is revoked (before its row
/// is even looked up), when its account is reset, and by <see cref="WriteGrantSweep"/> once its row is missing, revoked,
/// expired or fails its integrity tag. Reads may rely on what a secret's keys open; writes gain nothing from keys, and
/// someone who can write the database could put back an old credential row with its old integrity tag (one revoked
/// since). Such a row is not in this file, so it cannot write. A missing file grants nothing (fail closed): after losing
/// the data volume, make write credentials again. Every change builds a new table, writes it durably and only then
/// replaces the one in memory, under one lock (the instance runs as one replica).
/// </summary>
public sealed class WriteGrants(IOptions<InstanceKeyOptions> options, TimeProvider time)
{
    private readonly Lock gate = new();

    private Dictionary<Guid, WriteGrant>? entries;

    /// <summary>Records that the credential may write. Call before its row commits; a failure stops the commit.</summary>
    public void Grant(Guid credentialId, Guid userId)
    {
        lock (gate)
        {
            if (Load().TryGetValue(credentialId, out var grant) && grant.UserId == userId)
            {
                return;
            }

            Store(new Dictionary<Guid, WriteGrant>(Load()) { [credentialId] = new WriteGrant { UserId = userId, GrantedAt = time.GetUtcNow() } });
        }
    }

    /// <summary>Removes the credential of <paramref name="userId"/>, if recorded.</summary>
    public void Withdraw(Guid credentialId, Guid userId)
    {
        lock (gate)
        {
            if (Load().TryGetValue(credentialId, out var grant) && grant.UserId == userId)
            {
                var next = new Dictionary<Guid, WriteGrant>(Load());
                next.Remove(credentialId);
                Store(next);
            }
        }
    }

    /// <summary>Removes every credential of the account. Call before a reset or deletion commits.</summary>
    public void WithdrawAccount(Guid userId)
    {
        lock (gate)
        {
            if (Load().Values.Any(g => g.UserId == userId))
            {
                Store(Load().Where(e => e.Value.UserId != userId).ToDictionary());
            }
        }
    }

    /// <summary>Whether the credential is recorded for exactly this account.</summary>
    public bool Allows(Guid credentialId, Guid userId)
    {
        lock (gate)
        {
            return Load().TryGetValue(credentialId, out var grant) && grant.UserId == userId;
        }
    }

    /// <summary>The recorded credentials granted before <paramref name="before"/>, for the sweep.</summary>
    public IReadOnlyList<(Guid CredentialId, Guid UserId)> GrantedBefore(DateTimeOffset before)
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.GrantedAt < before).Select(e => (e.Key, e.Value.UserId))];
        }
    }

    private Dictionary<Guid, WriteGrant> Load() => entries ??= DurableJsonFile.Read<WriteGrant>(options.Value.WriteGrantFile);

    // Called under the lock; a failed write leaves memory as it was.
    private void Store(Dictionary<Guid, WriteGrant> next)
    {
        DurableJsonFile.Write(options.Value.WriteGrantFile, next);
        entries = next;
    }
}
