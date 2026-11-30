// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Push;

/// <summary>
/// Asks for a silent hint to a phone that has a new queued write, at most one per phone every <see cref="MinInterval"/>
/// (the phone fetches everything waiting when it wakes, and polls anyway). Without APNs enabled it does nothing. Hints
/// are handed to <see cref="PushHintWorker"/> through a bounded queue, so a write never waits for Apple; when the queue
/// is full, hints are dropped. The per-phone times live in this process (the instance runs as one replica).
/// </summary>
public sealed class PushHints(IOptions<ApnsOptions> options, TimeProvider time)
{
    public const int QueueCapacity = 1000;

    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(20);

    private readonly Channel<(Guid UserId, Guid DeviceId)> queue = Channel.CreateBounded<(Guid, Guid)>(
        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private readonly Lock gate = new();

    private readonly Dictionary<Guid, DateTimeOffset> lastHint = [];

    internal ChannelReader<(Guid UserId, Guid DeviceId)> Reader => queue.Reader;

    public void Notify(Guid userId, Guid deviceId)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        var now = time.GetUtcNow();
        lock (gate)
        {
            if (lastHint.TryGetValue(deviceId, out var last) && now - last < MinInterval)
            {
                return;
            }

            lastHint[deviceId] = now;
        }

        queue.Writer.TryWrite((userId, deviceId));
    }
}
