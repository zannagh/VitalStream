// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// The phones the server may seal data to, kept in a file outside Postgres (<see cref="InstanceKeyOptions.DeviceGrantFile"/>):
/// device id to account and the SHA-256 of the X25519 key it enrolled with. A device is recorded before its enrollment
/// commits, suspended before a reset commits (and resumed when its owner confirms it, only if its stored key still
/// hashes the same), and removed before an unpairing commits. Someone who can write the database can insert a device row
/// with their own key, swap a key, or clear an unpairing; none of these is in the file with that key, so nothing is
/// sealed to it and it gets no queued writes or hints. A missing file grants nothing: after losing the data volume, or
/// for phones paired before the file existed, pair the phone again. Every change builds a new table, writes it durably
/// and only then replaces the one in memory, under one lock (the instance runs as one replica).
/// </summary>
public sealed class DeviceGrants(IOptions<InstanceKeyOptions> options, TimeProvider time)
{
    private readonly Lock gate = new();

    private Dictionary<Guid, DeviceGrant>? entries;

    /// <summary>Records an enrolling phone. Call before its row commits; a failure stops the commit.</summary>
    public void Grant(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        var grant = new DeviceGrant { UserId = userId, KeyHash = SHA256.HashData(publicKey), GrantedAt = time.GetUtcNow() };
        lock (gate)
        {
            Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = grant });
        }
    }

    /// <summary>Records a recovery device. Call before its row commits; a failure stops the commit.</summary>
    public void GrantRecovery(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        var grant = new DeviceGrant { UserId = userId, KeyHash = SHA256.HashData(publicKey), GrantedAt = time.GetUtcNow(), Recovery = true };
        lock (gate)
        {
            Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = grant });
        }
    }

    /// <summary>Records the phone enrolling with a setup code. Call before its row commits; a failure stops the commit.</summary>
    public void GrantSetupPhone(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        var grant = new DeviceGrant { UserId = userId, KeyHash = SHA256.HashData(publicKey), GrantedAt = time.GetUtcNow(), SetupPhone = true };
        lock (gate)
        {
            Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = grant });
        }
    }

    /// <summary>Whether the device is recorded for this account as the phone that enrolled with a setup code.</summary>
    public bool IsSetupPhone(Guid deviceId, Guid userId)
    {
        lock (gate)
        {
            return Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId && grant.SetupPhone;
        }
    }

    /// <summary>Whether the device is recorded for this account as a recovery device.</summary>
    public bool IsRecovery(Guid deviceId, Guid userId)
    {
        lock (gate)
        {
            return Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId && grant.Recovery;
        }
    }

    /// <summary>Removes the phone of <paramref name="userId"/>, if recorded. Call before its unpairing commits.</summary>
    public void Withdraw(Guid deviceId, Guid userId)
    {
        lock (gate)
        {
            if (Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId)
            {
                var next = new Dictionary<Guid, DeviceGrant>(Load());
                next.Remove(deviceId);
                Store(next);
            }
        }
    }

    /// <summary>
    /// Holds back an unpairing: the phone gets nothing sealed, confirming it never resumes it, and it may sign in only to
    /// cancel the pending reset (<see cref="IsUnpairPending"/>).
    /// </summary>
    public void SuspendForUnpair(Guid deviceId, Guid userId)
    {
        lock (gate)
        {
            if (Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId && !grant.UnpairPending)
            {
                var held = Copy(grant, suspended: true);
                held.UnpairPending = true;
                Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = held });
            }
        }
    }

    /// <summary>Whether the phone's grant is an unpairing held back for a pending reset.</summary>
    public bool IsUnpairPending(Guid deviceId, Guid userId)
    {
        lock (gate)
        {
            return Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId && grant.UnpairPending;
        }
    }

    /// <summary>The account's phones whose unpairing is held back for a pending reset. Changes nothing.</summary>
    public IReadOnlyList<Guid> UnpairPendingOf(Guid userId)
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.UserId == userId && e.Value.UnpairPending).Select(e => e.Key)];
        }
    }

    /// <summary>The accounts with at least one held-back unpairing. Changes nothing.</summary>
    public IReadOnlyList<Guid> AccountsWithUnpairPending()
    {
        lock (gate)
        {
            return [.. Load().Values.Where(g => g.UnpairPending).Select(g => g.UserId).Distinct()];
        }
    }

    /// <summary>Withdraws those of <paramref name="deviceIds"/> that are still held back for the account. Repeat-safe.</summary>
    public void WithdrawUnpairPending(Guid userId, IReadOnlyCollection<Guid> deviceIds)
    {
        lock (gate)
        {
            var gone = Load().Where(e => deviceIds.Contains(e.Key) && e.Value.UserId == userId && e.Value.UnpairPending).Select(e => e.Key).ToList();
            if (gone.Count > 0)
            {
                Store(Load().Where(e => !gone.Contains(e.Key)).ToDictionary());
            }
        }
    }

    /// <summary>Removes every phone of the account, held back or not. Call before its deletion commits.</summary>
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

    /// <summary>Suspends every phone of the account. Call before a reset commits.</summary>
    public void SuspendAccount(Guid userId)
    {
        lock (gate)
        {
            if (Load().Values.Any(g => g.UserId == userId && !g.Suspended))
            {
                Store(Load().ToDictionary(e => e.Key, e => e.Value.UserId == userId ? Copy(e.Value, suspended: true) : e.Value));
            }
        }
    }

    /// <summary>Lifts a reset's suspension, only if <paramref name="publicKey"/> is the key the phone enrolled with.</summary>
    public bool Resume(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        lock (gate)
        {
            // A held-back unpairing is never lifted by confirming the phone.
            if (!Load().TryGetValue(deviceId, out var grant) || grant.UserId != userId || grant.UnpairPending || !Matches(grant, publicKey))
            {
                return false;
            }

            if (grant.Suspended)
            {
                Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = Copy(grant, suspended: false) });
            }

            return true;
        }
    }

    /// <summary>
    /// Whether the phone is recorded for this account with exactly this key, suspended or not: what a phone needs to
    /// sign in at all (a suspended one still confirms itself after a reset or cancels it).
    /// </summary>
    public bool Names(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        lock (gate)
        {
            return Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId && Matches(grant, publicKey);
        }
    }

    /// <summary>
    /// Binds the APNs token a phone registered (or, with null, removes it) to its grant, only for a phone recorded with
    /// exactly this key and not suspended; false otherwise. A token set in the database alone is never sent to.
    /// </summary>
    public bool BindPushToken(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey, string? pushToken)
    {
        lock (gate)
        {
            if (!Load().TryGetValue(deviceId, out var grant) || grant.UserId != userId || grant.Suspended || !Matches(grant, publicKey))
            {
                return false;
            }

            var hash = pushToken is null ? null : TokenHash(pushToken);
            Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = Copy(grant, grant.Suspended, hash, replaceToken: true) });
            return true;
        }
    }

    /// <summary>Whether <paramref name="pushToken"/> is the token the phone bound to its grant.</summary>
    public bool PushTokenMatches(Guid deviceId, Guid userId, string pushToken)
    {
        lock (gate)
        {
            return Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId
                && grant.PushTokenHash is { } bound && CryptographicOperations.FixedTimeEquals(bound, TokenHash(pushToken));
        }
    }

    /// <summary>
    /// Whether the phone is recorded for this account with exactly this key, not suspended, no recovery device and not a
    /// setup phone.
    /// </summary>
    public bool Allows(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        lock (gate)
        {
            return Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId && !grant.Suspended && !grant.Recovery
                && !grant.SetupPhone && Matches(grant, publicKey);
        }
    }

    /// <summary>The recorded phones granted before <paramref name="before"/>, for the sweep.</summary>
    public IReadOnlyList<(Guid DeviceId, Guid UserId)> GrantedBefore(DateTimeOffset before)
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.GrantedAt < before).Select(e => (e.Key, e.Value.UserId))];
        }
    }

    private static bool Matches(DeviceGrant grant, ReadOnlySpan<byte> publicKey) =>
        CryptographicOperations.FixedTimeEquals(grant.KeyHash, SHA256.HashData(publicKey));

    private static DeviceGrant Copy(DeviceGrant grant, bool suspended, byte[]? pushTokenHash = null, bool replaceToken = false) => new()
    {
        UserId = grant.UserId,
        KeyHash = grant.KeyHash,
        Suspended = suspended,
        GrantedAt = grant.GrantedAt,
        UnpairPending = grant.UnpairPending,
        Recovery = grant.Recovery,
        SetupPhone = grant.SetupPhone,
        PushTokenHash = replaceToken ? pushTokenHash : grant.PushTokenHash,
    };

    private static byte[] TokenHash(string pushToken) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pushToken));

    private Dictionary<Guid, DeviceGrant> Load() => entries ??= DurableJsonFile.Read<DeviceGrant>(options.Value.DeviceGrantFile);

    // Called under the lock; a failed write leaves memory as it was.
    private void Store(Dictionary<Guid, DeviceGrant> next)
    {
        DurableJsonFile.Write(options.Value.DeviceGrantFile, next);
        entries = next;
    }
}
