// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Sealed keys on their way from the pinned phone to a new phone, held in memory for <see cref="Lifetime"/>: one per
/// account, the newest replacing the one before. Nothing in them is readable by the server.
/// </summary>
public sealed class PhoneHandoffs(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, PhoneHandoff> handoffs = [];

    public void Put(Guid userId, PhoneHandoffUpload upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        lock (gate)
        {
            handoffs[userId] = new PhoneHandoff(
                upload.HandoffId, upload.ToDeviceId, upload.ToUploadKey!, upload.Enc!, upload.Ciphertext!, time.GetUtcNow() + Lifetime);
        }
    }

    /// <summary>The handoff for <paramref name="deviceId"/>, while it lasts; null otherwise.</summary>
    public PhoneHandoff? Find(Guid userId, Guid deviceId)
    {
        lock (gate)
        {
            return handoffs.TryGetValue(userId, out var handoff) && handoff.ToDeviceId == deviceId && time.GetUtcNow() < handoff.Until
                ? handoff
                : null;
        }
    }

    /// <summary>Ends <paramref name="handoffId"/>; a newer handoff of the account stays.</summary>
    public void End(Guid userId, Guid handoffId)
    {
        lock (gate)
        {
            if (handoffs.TryGetValue(userId, out var handoff) && handoff.HandoffId == handoffId)
            {
                handoffs.Remove(userId);
            }
        }
    }

    public override string ToString() => nameof(PhoneHandoffs);
}
