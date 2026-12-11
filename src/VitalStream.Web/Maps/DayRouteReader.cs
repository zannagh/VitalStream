// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Maps;

/// <summary>
/// How a day's workout routes are put together from their records: the reference of the shared vector
/// <c>test/vectors/context-routes.json</c>, which the browser reader's port (wwwroot/js/sealed/routes.js) must match. A
/// route's summary and chunks all carry the series' own start and end, so a series is the records of one start and end,
/// up to <see cref="MaxSeries"/> of them. Past <see cref="MaxPoints"/> the routes are thinned evenly, first and last
/// points kept.
/// </summary>
public static class DayRouteReader
{
    public const int MaxSeries = 8;

    public const int MaxPoints = 12_000;

    /// <summary>
    /// The series of the listed records: one per start and end, those that end in the day or later, oldest first, at most
    /// <see cref="MaxSeries"/>; <c>More</c> says some were left out.
    /// </summary>
    public static (List<(long StartUs, long EndUs)> Series, bool More) SeriesOf(IReadOnlyList<DecryptedSample> listed, long fromUs)
    {
        ArgumentNullException.ThrowIfNull(listed);
        var series = listed.Where(s => s.EndUs >= fromUs).Select(s => (s.StartUs, s.EndUs)).Distinct().OrderBy(s => s.StartUs).ToList();
        return ([.. series.Take(MaxSeries)], series.Count > MaxSeries);
    }

    /// <summary>The routes the samples hold, oldest first, and whether any of their points are missing.</summary>
    public static (List<WorkoutRoute> Routes, bool Incomplete) Assemble(IReadOnlyList<DecryptedSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var summaries = samples.Select(s => (s.Uuid, Summary: RouteChunk.SummaryOf(s.Payload))).Where(s => s.Summary is not null).ToList();
        var chunks = samples.Select(s => (Sample: s, Chunk: RouteChunk.Read(s.Payload))).ToList();
        var incomplete = chunks.Count(c => c.Chunk is null) > summaries.Count || summaries.Any(s => s.Summary!.Value.Omitted > 0);
        var routes = new List<WorkoutRoute>();
        foreach (var series in chunks.Where(c => c.Chunk is not null).GroupBy(c => c.Chunk!.Series))
        {
            // A chunk index seen twice counts once; a gap in the indexes is a missing chunk.
            var parts = series.GroupBy(c => c.Chunk!.Index).Select(g => g.First()).OrderBy(c => c.Chunk!.Index).ToList();
            var expected = summaries.FirstOrDefault(s => s.Uuid == series.Key).Summary?.Chunks;
            List<RoutePoint> points = [.. parts.SelectMany(c => c.Chunk!.Points)];
            incomplete |= parts.Any(c => c.Chunk!.Unreadable > 0) || (expected is { } count && count > parts.Count)
                || parts[^1].Chunk!.Index != parts.Count - 1;
            if (points.Count > 0)
            {
                routes.Add(new WorkoutRoute(parts[0].Sample.StartUs, parts.Max(c => c.Sample.EndUs), points));
            }
        }

        // Summaries whose chunks are not here at all.
        incomplete |= summaries.Any(s => s.Summary!.Value.Chunks > 0 && chunks.All(c => c.Chunk?.Series != s.Uuid));
        return ([.. routes.OrderBy(r => r.StartUs)], incomplete);
    }

    /// <summary>The routes within <see cref="MaxPoints"/> together: every route keeps an even share of its points.</summary>
    public static (List<WorkoutRoute> Routes, bool Thinned) Thin(IReadOnlyList<WorkoutRoute> routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var total = routes.Sum(r => r.Points.Count);
        if (total <= MaxPoints)
        {
            return ([.. routes], false);
        }

        var stride = (total + MaxPoints - 1) / MaxPoints;
        return ([.. routes.Select(r => r with { Points = [.. r.Points.Where((_, i) => i % stride == 0 || i == r.Points.Count - 1)] })], true);
    }

    /// <summary>The route with the readable workout that overlaps it most, if any; of equal ones the first read.</summary>
    public static WorkoutRoute WithWorkout(WorkoutRoute route, IReadOnlyList<DecryptedSample> workouts)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(workouts);
        var match = workouts
            .Select(w => (Sample: w, Kind: WorkoutKinds.Read(w.Payload), Overlap: Math.Min(w.EndUs, route.EndUs) - Math.Max(w.StartUs, route.StartUs)))
            .Where(w => w.Kind is not null && w.Overlap >= 0)
            .OrderByDescending(w => w.Overlap)
            .FirstOrDefault();
        return match.Kind is null ? route : route with { Activity = match.Kind, WorkoutSpan = (match.Sample.StartUs, match.Sample.EndUs) };
    }
}
