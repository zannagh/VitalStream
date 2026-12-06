// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Maps;

/// <summary>
/// Reads the workout routes that run in a day through <see cref="SampleBrowser"/>, so under the same unlocked-session
/// rule as the rest of the page. The caller asks only for an account with the routes group. A route's summary and
/// chunks all carry the series' own start and end, so a series is the records of one start and end: the day's records
/// are listed first (chunks stay sealed, being over a view's limit), then each of up to <see cref="MaxSeries"/> series
/// is read whole, its chunks in their order. Past <see cref="MaxPoints"/> the routes are thinned evenly, first and last
/// points kept.
/// </summary>
public static class DayRouteReader
{
    public const string RouteType = "HKWorkoutRouteTypeIdentifier";

    public const string WorkoutType = "HKWorkoutTypeIdentifier";

    public const int MaxSeries = 8;

    public const int MaxPoints = 12_000;

    /// <summary>Records listed per day: every record of <see cref="MaxSeries"/> full series, and some to spare.</summary>
    public const int MaxListed = 3 * SampleBrowser.MaxRows;

    /// <summary>Workout records read for the routes' labels: every one of a busy day, and more.</summary>
    public const int MaxWorkouts = 5 * SampleBrowser.MaxRows;

    /// <summary>How long before the day a route that runs into it may have started.</summary>
    public const long LeadUs = 24L * 3600 * 1_000_000;

    /// <summary>The day's routes, or null when the session is locked.</summary>
    public static async Task<DayRoutes?> ReadAsync(
        SampleBrowser browser,
        Guid userId,
        Guid sessionId,
        long fromUs,
        long beforeUs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        if (await ListAsync(browser, userId, sessionId, fromUs, beforeUs, cancellationToken) is not { } list)
        {
            return null;
        }

        var (listed, cut) = list;

        var (series, more) = SeriesOf(listed, fromUs);
        var incomplete = cut || more;
        var routes = new List<WorkoutRoute>();
        foreach (var (startUs, endUs) in series)
        {
            var query = new SampleQuery(RouteType, startUs, startUs + 1);
            if (await browser.ReadWholeAsync(userId, sessionId, query, SampleBrowser.MaxWholeRows, cancellationToken) is not { } read)
            {
                return null;
            }

            var (found, missing) = Assemble([.. read.Samples.Where(s => s.EndUs == endUs)]);
            routes.AddRange(found);
            incomplete |= missing || read.MoreExist;
        }

        if (routes.Count == 0)
        {
            return new DayRoutes([], incomplete) { FromUs = fromUs, BeforeUs = beforeUs };
        }

        var workoutQuery = new SampleQuery(WorkoutType, routes.Min(r => r.StartUs) - LeadUs, beforeUs);
        if (await PagesAsync(browser, userId, sessionId, workoutQuery, MaxWorkouts, cancellationToken) is not { } workouts)
        {
            return null;
        }

        var (thinned, cutDown) = Thin(routes);
        return new DayRoutes([.. thinned.Select(r => WithWorkout(r, workouts.Listed))], incomplete || cutDown) { FromUs = fromUs, BeforeUs = beforeUs };
    }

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

    // The records of the routes that start from a day before the day to its end; chunks come back sealed, as they are
    // over a view's limit.
    private static Task<(List<DecryptedSample> Listed, bool Cut)?> ListAsync(
        SampleBrowser browser,
        Guid userId,
        Guid sessionId,
        long fromUs,
        long beforeUs,
        CancellationToken cancellationToken) =>
        PagesAsync(browser, userId, sessionId, new SampleQuery(RouteType, fromUs - LeadUs, beforeUs), MaxListed, cancellationToken);

    // The query's records, newest first, page by page up to about max; null when the session is locked. Cut says some
    // were left out.
    private static async Task<(List<DecryptedSample> Listed, bool Cut)?> PagesAsync(
        SampleBrowser browser,
        Guid userId,
        Guid sessionId,
        SampleQuery query,
        int max,
        CancellationToken cancellationToken)
    {
        var listed = new List<DecryptedSample>();
        while (true)
        {
            if (await browser.ReadAsync(userId, sessionId, query, cancellationToken) is not { } page)
            {
                return null;
            }

            listed.AddRange(page.Samples);
            if (!page.MoreExist || page.Samples.Count == 0)
            {
                return (listed, false);
            }

            if (listed.Count >= max)
            {
                return (listed, true);
            }

            query = query with { AfterUs = page.Samples[0].StartUs, AfterUuid = page.Samples[0].Uuid };
        }
    }
}
