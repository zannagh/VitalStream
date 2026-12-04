// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// At most <see cref="MaxInFlight"/> uploads and deletes of one device at a time; a further one gets 429 at once
/// instead of queuing on the account lock. One the phone gave up on no longer counts, also while the server still finishes
/// it; only one of those can be past the account lock at a time. In memory, like the other limits (one replica only).
/// </summary>
public sealed class DeviceUploadGate
{
    public const int MaxInFlight = 2;

    private readonly Dictionary<Guid, int> inFlight = [];

    private readonly Lock gate = new();

    /// <summary>
    /// A lease to dispose when the request ends, or null when the device has too many in flight. The place is also given
    /// back as soon as <paramref name="abandoned"/> (the client's) is cancelled.
    /// </summary>
    public IDisposable? TryEnter(Guid deviceId, CancellationToken abandoned = default)
    {
        lock (gate)
        {
            var count = inFlight.GetValueOrDefault(deviceId);
            if (count >= MaxInFlight)
            {
                return null;
            }

            inFlight[deviceId] = count + 1;
            return DeviceUploadLease.Start(() => Leave(deviceId), abandoned);
        }
    }

    private void Leave(Guid deviceId)
    {
        lock (gate)
        {
            if (inFlight.TryGetValue(deviceId, out var count) && count > 1)
            {
                inFlight[deviceId] = count - 1;
            }
            else
            {
                inFlight.Remove(deviceId);
            }
        }
    }
}
