// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Maps;

/// <summary>
/// Reads a whole day of location records for the map, a page at a time through <see cref="SampleBrowser"/>, so under the
/// same unlocked-session rule as the page's list. Visits are read first and track points last, so a day too full for
/// the map loses track points first and visits last, as the phone's log does.
/// </summary>
public static class DayLocationReader
{
    public const string LocationType = "VitalStreamContextLocation";

    public const string VisitType = "VitalStreamContextVisit";

    public const string TrackType = "VitalStreamContextTrack";

    /// <summary>A workout's start and end, which the phone records at the first and last point of its route.</summary>
    public const string WorkoutType = "VitalStreamContextWorkout";

    public const int MaxRecords = 10 * SampleBrowser.MaxRows;

    /// <summary>The types that hold positions, in the order they are read.</summary>
    public static readonly IReadOnlyList<string> LocationTypes = [VisitType, WorkoutType, LocationType, TrackType];

    /// <summary>The locations of the records starting in the range, or null when the session is locked.</summary>
    public static async Task<DayLocations?> ReadAsync(
        SampleBrowser browser, Guid userId, Guid sessionId, long fromUs, long beforeUs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var records = new List<DecryptedSample>();
        var more = false;
        foreach (var type in LocationTypes)
        {
            if (await ReadTypeAsync(browser, userId, sessionId, new SampleQuery(type, fromUs, beforeUs), records, cancellationToken) is not { } typeMore)
            {
                return null;
            }

            more |= typeMore;
        }

        var points = records.Select(ContextEventText.PointOf).OfType<LocationPoint>().OrderBy(p => p.AtUs).ToList();
        return new DayLocations(points, records.Count - points.Count, more);
    }

    // Adds one type's records to the day's while the budget lasts. Null when the session is locked, else whether a record
    // of the type was left out: a full budget still reads one page, to know.
    private static async Task<bool?> ReadTypeAsync(
        SampleBrowser browser, Guid userId, Guid sessionId, SampleQuery query, List<DecryptedSample> records, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (await browser.ReadAsync(userId, sessionId, query, cancellationToken) is not { } page)
            {
                return null;
            }

            if (records.Count >= MaxRecords)
            {
                return page.Samples.Count > 0;
            }

            records.AddRange(page.Samples);
            if (!page.MoreExist || page.Samples.Count == 0)
            {
                return false;
            }

            // A page is in time order, so its first sample is the oldest one read.
            query = query with { AfterUs = page.Samples[0].StartUs, AfterUuid = page.Samples[0].Uuid };
        }
    }
}
