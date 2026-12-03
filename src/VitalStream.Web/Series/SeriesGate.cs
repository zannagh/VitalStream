// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>Bounds the series reads that run at once, since each holds a database connection and decrypts many samples.</summary>
public sealed class SeriesGate
{
    public const int PerAccount = 2;

    public const int Total = 3;

    private readonly Lock gate = new();

    private readonly Dictionary<Guid, int> running = [];

    private int total;

    public SeriesStart TryEnter(Guid userId)
    {
        lock (gate)
        {
            var own = running.GetValueOrDefault(userId);
            if (own >= PerAccount)
            {
                return SeriesStart.AccountBusy;
            }

            if (total >= Total)
            {
                return SeriesStart.ServerBusy;
            }

            running[userId] = own + 1;
            total++;
            return SeriesStart.Granted;
        }
    }

    /// <summary>Gives back a slot that <see cref="TryEnter"/> granted.</summary>
    public void Leave(Guid userId)
    {
        lock (gate)
        {
            total--;
            if (--running[userId] == 0)
            {
                running.Remove(userId);
            }
        }
    }
}
