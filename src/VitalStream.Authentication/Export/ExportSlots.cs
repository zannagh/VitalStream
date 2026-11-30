// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Export;

/// <summary>
/// One export per account at a time, and at most <see cref="ExportOptions.DailyExports"/> started per account and UTC
/// day, counted in this process (one replica; a restart resets the count).
/// </summary>
public sealed class ExportSlots(IOptions<ExportOptions> options, TimeProvider time)
{
    private readonly Lock gate = new();

    private readonly HashSet<Guid> running = [];

    private readonly Dictionary<Guid, (DateOnly Day, int Count)> started = [];

    public ExportStart TryBegin(Guid userId)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        lock (gate)
        {
            if (running.Contains(userId))
            {
                return ExportStart.Busy;
            }

            var count = started.TryGetValue(userId, out var day) && day.Day == today ? day.Count : 0;
            if (count >= options.Value.DailyExports)
            {
                return ExportStart.DailyLimit;
            }

            foreach (var stale in started.Where(e => e.Value.Day != today).Select(e => e.Key).ToList())
            {
                started.Remove(stale);
            }

            started[userId] = (today, count + 1);
            running.Add(userId);
            return ExportStart.Granted;
        }
    }

    public void End(Guid userId)
    {
        lock (gate)
        {
            running.Remove(userId);
        }
    }
}
