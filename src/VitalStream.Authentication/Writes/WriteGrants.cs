// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The API credentials that may queue writes, kept in a file outside Postgres
/// (<see cref="InstanceKeyOptions.WriteGrantFile"/>): credential id to account. A credential with a write scope is
/// recorded before its row commits, and removed before its revocation commits and when its account is reset. Reads may
/// rely on what a secret's keys open; writes gain nothing from keys, and someone who can write the database could put
/// back an old credential row with its old integrity tag (one revoked since). Such a row is not in this file, so it
/// cannot write. A missing file grants nothing (fail closed): after losing the data volume, make write credentials again.
/// Every change builds a new table, writes it durably and only then replaces the one in memory, under one lock (the
/// instance runs as one replica).
/// </summary>
public sealed class WriteGrants(IOptions<InstanceKeyOptions> options)
{
    private readonly Lock gate = new();

    private Dictionary<Guid, Guid>? entries;

    /// <summary>Records that the credential may write. Call before its row commits; a failure stops the commit.</summary>
    public void Grant(Guid credentialId, Guid userId)
    {
        lock (gate)
        {
            if (Load().TryGetValue(credentialId, out var owner) && owner == userId)
            {
                return;
            }

            Store(new Dictionary<Guid, Guid>(Load()) { [credentialId] = userId });
        }
    }

    /// <summary>Removes the credential of <paramref name="userId"/>, if recorded. Call before its revocation commits.</summary>
    public void Withdraw(Guid credentialId, Guid userId)
    {
        lock (gate)
        {
            if (Load().TryGetValue(credentialId, out var owner) && owner == userId)
            {
                var next = new Dictionary<Guid, Guid>(Load());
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
            if (Load().ContainsValue(userId))
            {
                Store(Load().Where(e => e.Value != userId).ToDictionary());
            }
        }
    }

    /// <summary>Whether the credential is recorded for exactly this account.</summary>
    public bool Allows(Guid credentialId, Guid userId)
    {
        lock (gate)
        {
            return Load().TryGetValue(credentialId, out var owner) && owner == userId;
        }
    }

    private Dictionary<Guid, Guid> Load() => entries ??= DurableJsonFile.Read<Guid>(options.Value.WriteGrantFile);

    // Called under the lock; a failed write leaves memory as it was.
    private void Store(Dictionary<Guid, Guid> next)
    {
        DurableJsonFile.Write(options.Value.WriteGrantFile, next);
        entries = next;
    }
}
