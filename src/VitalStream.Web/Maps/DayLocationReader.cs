// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Maps;

/// <summary>
/// Reads a whole day of location records for the map, a page at a time through <see cref="SampleBrowser"/>, so under the
/// same unlocked-session rule as the page's list.
/// </summary>
public static class DayLocationReader
{
    public const string LocationType = "VitalStreamContextLocation";

    public const int MaxRecords = 10 * SampleBrowser.MaxRows;

    /// <summary>The locations of the records starting in the range, or null when the session is locked.</summary>
    public static async Task<DayLocations?> ReadAsync(
        SampleBrowser browser, Guid userId, Guid sessionId, long fromUs, long beforeUs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var records = new List<DecryptedSample>();
        var query = new SampleQuery(LocationType, fromUs, beforeUs);
        bool more;
        do
        {
            if (await browser.ReadAsync(userId, sessionId, query, cancellationToken) is not { } page)
            {
                return null;
            }

            records.AddRange(page.Samples);
            more = page.MoreExist && page.Samples.Count > 0;
            if (more)
            {
                // A page is in time order, so its first sample is the oldest one read.
                query = query with { AfterUs = page.Samples[0].StartUs, AfterUuid = page.Samples[0].Uuid };
            }
        }
        while (more && records.Count < MaxRecords);

        var points = records.Select(ContextEventText.PointOf).OfType<LocationPoint>().OrderBy(p => p.AtUs).ToList();
        return new DayLocations(points, records.Count - points.Count, more);
    }
}
