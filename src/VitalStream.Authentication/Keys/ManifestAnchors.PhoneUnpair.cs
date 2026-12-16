// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// A held unpairing of the phone that holds the keys, kept in the anchor file outside Postgres, so that the database alone
/// can neither shorten the wait nor make one up.
/// </summary>
public sealed partial class ManifestAnchors
{
    /// <summary>Records a held unpairing. Call under the account's lock; while one waits, nothing changes (never replaced).</summary>
    public void RecordPhoneUnpair(Guid userId, HeldPhoneUnpair unpair) =>
        ChangeOrAdd(userId, entry => entry.PhoneUnpair is null, entry => entry.PhoneUnpair = unpair);

    /// <summary>Forgets the held unpairing if it is still <paramref name="unpair"/>: refused by the phone, or carried out.</summary>
    public void EndPhoneUnpair(Guid userId, HeldPhoneUnpair unpair) =>
        ChangeOrAdd(userId, entry => entry.PhoneUnpair == unpair, entry => entry.PhoneUnpair = null);

    /// <summary>Forgets the held unpairing of <paramref name="deviceId"/>, if any: that device was unpaired another way.</summary>
    public void EndPhoneUnpairOf(Guid userId, Guid deviceId) =>
        Change(userId, entry => entry.PhoneUnpair?.DeviceId == deviceId, entry => entry.PhoneUnpair = null);

    /// <summary>The held unpairing of the account, if any.</summary>
    public HeldPhoneUnpair? PhoneUnpairOf(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.PhoneUnpair;
        }
    }

    /// <summary>The accounts whose held unpairing has waited <paramref name="wait"/> by <paramref name="now"/>.</summary>
    public IReadOnlyList<Guid> DuePhoneUnpairs(DateTimeOffset now, TimeSpan wait)
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.PhoneUnpair is { } held && held.RequestedAt + wait <= now).Select(e => e.Key)];
        }
    }
}
