// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// A heartbeat series or workout route is stored as a summary and up to 64 chunk samples that all carry the series' own
/// start and end (their ids are keyed on the phone, so nothing else links them). Deleting the summary deletes the other
/// live samples of the same device, type, start and end with it, and the whole counts once against the device's delete
/// allowance.
/// </summary>
internal static class SeriesSiblings
{
    public const int MaxPerSeries = 64;

    public static readonly string[] Types = ["HKDataTypeIdentifierHeartbeatSeries", "HKWorkoutRouteTypeIdentifier"];

    /// <summary>The other live samples that belong to those of <paramref name="leaders"/> that are series.</summary>
    public static async Task<List<Guid>> OfAsync(IQueryable<Sample> mine, IReadOnlyCollection<Guid> leaders, CancellationToken cancellationToken)
    {
        var series = await mine.Where(s => leaders.Contains(s.Uuid) && Types.Contains(s.Type))
            .Select(s => new { s.Uuid, s.Type, s.StartUs, s.EndUs }).ToListAsync(cancellationToken);
        var found = new HashSet<Guid>();
        foreach (var one in series)
        {
            var rows = await mine.Where(o => o.Type == one.Type && o.StartUs == one.StartUs && o.EndUs == one.EndUs && o.Uuid != one.Uuid && o.DeletedAt == null)
                .OrderBy(o => o.Uuid).Take(MaxPerSeries).Select(o => o.Uuid).ToListAsync(cancellationToken);
            found.UnionWith(rows);
        }

        found.ExceptWith(leaders);
        return [.. found];
    }
}
