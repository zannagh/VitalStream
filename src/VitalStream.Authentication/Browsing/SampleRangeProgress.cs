// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>What a running read of a range has used of its limits.</summary>
internal sealed class SampleRangeProgress(SampleRangeLimits limits, TimeProvider time)
{
    private readonly long started = time.GetTimestamp();

    private long bytes;

    public int Rows { get; private set; }

    public long? OldestReadUs { get; private set; }

    public SampleRangeStop Stop { get; set; }

    /// <summary>Whether something was read and no further chunk may be opened.</summary>
    public bool OutOfTime => Rows > 0 && time.GetElapsedTime(started) >= limits.ReadTime;

    /// <summary>Records that every sample starting at or after <paramref name="fromUs"/> was read, and only older ones may be missing.</summary>
    public void CompleteFrom(long fromUs) => OldestReadUs = fromUs;

    /// <summary>How many of the next rows the limits still allow; sets <see cref="Stop"/> when that is not all.</summary>
    public int Take(IReadOnlyList<SampleRow> rows)
    {
        var taken = 0;
        foreach (var row in rows)
        {
            var size = row.Ciphertext?.Length ?? 0;
            if (Rows >= limits.MaxRows || bytes + size > limits.MaxTotalCiphertextBytes)
            {
                Stop = Rows >= limits.MaxRows ? SampleRangeStop.Rows : SampleRangeStop.Bytes;
                break;
            }

            Rows++;
            bytes += size;
            OldestReadUs = row.StartUs;
            taken++;
        }

        return taken;
    }
}
