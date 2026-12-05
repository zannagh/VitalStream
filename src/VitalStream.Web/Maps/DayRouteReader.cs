// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Maps;

/// <summary>
/// Reads the workout routes that start in a day, with their whole chunks, through <see cref="SampleBrowser"/>, so under
/// the same unlocked-session rule as the rest of the page. The caller asks only for an account with the routes group.
/// At most <see cref="MaxSamples"/> route records and <see cref="MaxPoints"/> points; the newest come first.
/// </summary>
public static class DayRouteReader
{
    public const string RouteType = "HKWorkoutRouteTypeIdentifier";

    public const string WorkoutType = "HKWorkoutTypeIdentifier";

    /// <summary>Route records read per day: a chunk is up to 64 KiB, so this keeps a page's read near 1 MiB.</summary>
    public const int MaxSamples = 16;

    public const int MaxPoints = 6000;

    // A workout may start the day before its route does.
    private const long WorkoutLeadUs = 24L * 3600 * 1_000_000;

    /// <summary>The day's routes, or null when the session is locked.</summary>
    public static async Task<DayRoutes?> ReadAsync(
        SampleBrowser browser, Guid userId, Guid sessionId, long fromUs, long beforeUs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        if (await browser.ReadWholeAsync(userId, sessionId, new SampleQuery(RouteType, fromUs, beforeUs), MaxSamples, cancellationToken) is not { } read)
        {
            return null;
        }

        if (read.Samples.Count == 0)
        {
            return DayRoutes.None;
        }

        if (await browser.ReadAsync(userId, sessionId, new SampleQuery(WorkoutType, fromUs - WorkoutLeadUs, beforeUs), cancellationToken) is not { } workouts)
        {
            return null;
        }

        var (routes, incomplete) = Assemble(read.Samples);
        return new DayRoutes([.. routes.Select(r => WithWorkout(r, workouts.Samples))], incomplete || read.MoreExist);
    }

    /// <summary>The routes the samples hold, oldest first, and whether any of their points are missing.</summary>
    public static (List<WorkoutRoute> Routes, bool Incomplete) Assemble(IReadOnlyList<DecryptedSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var summaries = samples.Select(s => (s.Uuid, Summary: RouteChunk.SummaryOf(s.Payload))).Where(s => s.Summary is not null).ToList();
        var chunks = samples.Select(s => (Sample: s, Chunk: RouteChunk.Read(s.Payload))).ToList();
        var incomplete = chunks.Count(c => c.Chunk is null) > summaries.Count || summaries.Any(s => s.Summary!.Value.Omitted > 0);
        var routes = new List<WorkoutRoute>();
        var budget = MaxPoints;
        foreach (var series in chunks.Where(c => c.Chunk is not null).GroupBy(c => c.Chunk!.Series))
        {
            var parts = series.OrderBy(c => c.Chunk!.Index).ToList();
            var expected = summaries.FirstOrDefault(s => s.Uuid == series.Key).Summary?.Chunks;
            var points = parts.SelectMany(c => c.Chunk!.Points).ToList();
            incomplete |= parts.Any(c => c.Chunk!.Unreadable > 0) || (expected is { } count && count > parts.Count) || points.Count > budget;
            points = points.Take(budget).ToList();
            budget -= points.Count;
            if (points.Count > 0)
            {
                routes.Add(new WorkoutRoute(parts[0].Sample.StartUs, parts.Max(c => c.Sample.EndUs), points));
            }
        }

        // Summaries whose chunks are not here at all.
        incomplete |= summaries.Any(s => s.Summary!.Value.Chunks > 0 && chunks.All(c => c.Chunk?.Series != s.Uuid));
        return ([.. routes.OrderBy(r => r.StartUs)], incomplete);
    }

    // The workout that overlaps the route most, if any is readable.
    private static WorkoutRoute WithWorkout(WorkoutRoute route, IReadOnlyList<DecryptedSample> workouts)
    {
        var match = workouts
            .Select(w => (Sample: w, Kind: WorkoutKinds.Read(w.Payload), Overlap: Math.Min(w.EndUs, route.EndUs) - Math.Max(w.StartUs, route.StartUs)))
            .Where(w => w.Kind is not null && (w.Overlap > 0 || (w.Sample.StartUs <= route.StartUs && route.StartUs <= w.Sample.EndUs)))
            .OrderByDescending(w => w.Overlap)
            .FirstOrDefault();
        return match.Kind is null ? route : route with { Activity = match.Kind, WorkoutSpan = (match.Sample.StartUs, match.Sample.EndUs) };
    }
}
