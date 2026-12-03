// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Series;

/// <summary>
/// Keeps the numbers of samples as they are read, newest first, and counts what has none. The newest number's unit is the
/// series' unit; numbers in another one are counted, not mixed in.
/// </summary>
internal sealed class SeriesCollector
{
    private readonly List<SeriesPoint> points = [];

    private int unreadable;

    private int tooLarge;

    private int noNumber;

    private int otherUnit;

    public string? Unit { get; private set; }

    public SeriesOmitted Omitted => new(unreadable, tooLarge, noNumber, otherUnit);

    public void Add(DecryptedSample sample)
    {
        // A payload cut for length cannot be parsed any more, so it was too large to read, not without a number.
        if (sample.TooLarge || sample.Shortened)
        {
            tooLarge++;
        }
        else if (sample.Payload is null)
        {
            unreadable++;
        }
        else if (SampleValue.Read(sample.Payload) is not { } value)
        {
            noNumber++;
        }
        else if (Unit is not null && Unit != value.Unit)
        {
            otherUnit++;
        }
        else
        {
            Unit = value.Unit;
            points.Add(new SeriesPoint(sample.StartUs, sample.EndUs, value.Number));
        }
    }

    public IReadOnlyList<SeriesPoint> OldestFirst() => [.. Enumerable.Reverse(points)];
}
