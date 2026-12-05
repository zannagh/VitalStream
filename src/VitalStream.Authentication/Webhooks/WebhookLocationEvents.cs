// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Which stored location records a webhook sends, by type the server can see: <c>visit</c> (arrived, left), <c>move</c>
/// (significant change, region exit, Wi-Fi fix) and <c>track</c> (activity points). Visits and moves by default. The
/// choice works forward only: a type chosen again is sent from the newest change at that moment, so what was passed
/// over is never sent later, not after a retry and not after a resync. Deletions always go. The choice decides what is
/// sent, not what the hook's key could open, so it is not under the row tag.
/// </summary>
public static class WebhookLocationEvents
{
    public const string Visit = "visit";

    public const string Move = "move";

    public const string Track = "track";

    /// <summary>A workout's start and end (<c>VitalStreamContextWorkout</c>), at the first and last point of its route.</summary>
    public const string Workout = "workout";

    public const int MaxCollectMinutes = 30;

    public static readonly IReadOnlyList<string> All = [Visit, Move, Track, Workout];

    /// <summary>
    /// The choice of a new hook that names none. It holds the workout records; hooks made before they existed do not get
    /// them until their owner adds them, so that a receiver never meets a record type it was not made for.
    /// </summary>
    public static readonly IReadOnlyList<string> Default = [Visit, Move, Workout];

    /// <summary>The choice in a fixed order, <see cref="Default"/> when nothing is named; null when it is empty or names anything else.</summary>
    public static IReadOnlyList<string>? Parse(IReadOnlyList<string?>? names)
    {
        if (names is null)
        {
            return Default;
        }

        return names.Count == 0 || names.Any(n => n is null || !All.Contains(n)) ? null : [.. All.Where(names.Contains)];
    }

    /// <summary>Whether a collect window of <paramref name="minutes"/> fits the choice: 0 to 30, above 0 only with track points.</summary>
    public static bool CollectFits(IReadOnlyList<string> chosen, int minutes) =>
        minutes is >= 0 and <= MaxCollectMinutes && (minutes == 0 || chosen.Contains(Track));

    /// <summary>The hook's choice now.</summary>
    public static IReadOnlyList<string> Of(Webhook webhook)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        return [.. All.Where(name => After(webhook, name) is not null)];
    }

    /// <summary>
    /// Sets the choice. A type chosen anew is sent after <paramref name="newest"/>, one kept keeps its point, one left out
    /// is no longer sent.
    /// </summary>
    public static void Apply(Webhook webhook, IReadOnlyList<string> chosen, int collectMinutes, long newest)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(chosen);
        long? Next(long? now, string name) => !chosen.Contains(name) ? null : now ?? newest;
        webhook.VisitsAfter = Next(webhook.VisitsAfter, Visit);
        webhook.MovesAfter = Next(webhook.MovesAfter, Move);
        webhook.TracksAfter = Next(webhook.TracksAfter, Track);
        webhook.WorkoutsAfter = Next(webhook.WorkoutsAfter, Workout);
        webhook.CollectMinutes = collectMinutes;
    }

    /// <summary>Whether two reads of a hook carry the same choice, so a body cut under one may go under the other.</summary>
    public static bool SameChoice(Webhook one, Webhook other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        return one.VisitsAfter == other.VisitsAfter && one.MovesAfter == other.MovesAfter && one.TracksAfter == other.TracksAfter
            && one.WorkoutsAfter == other.WorkoutsAfter;
    }

    /// <summary>Whether <paramref name="chosen"/> adds a type the hook does not send now.</summary>
    public static bool Widens(Webhook webhook, IReadOnlyList<string> chosen) => chosen.Except(Of(webhook)).Any();

    /// <summary>
    /// Whether a row of the hook's range goes: deletions and other groups always, a location record by its type. A
    /// location type no choice names yet is not sent.
    /// </summary>
    internal static bool Goes(Webhook webhook, ReadRow row) =>
        row.Deleted || row.Group != TypeGroup.Location || (After(webhook, NameOf(row.Type)) is { } after && row.ChangeSeq > after);

    private static string? NameOf(string type) => type switch
    {
        "VitalStreamContextVisit" => Visit,
        "VitalStreamContextLocation" => Move,
        "VitalStreamContextTrack" => Track,
        "VitalStreamContextWorkout" => Workout,
        _ => null,
    };

    private static long? After(Webhook webhook, string? name) => name switch
    {
        Visit => webhook.VisitsAfter,
        Move => webhook.MovesAfter,
        Track => webhook.TracksAfter,
        Workout => webhook.WorkoutsAfter,
        _ => null,
    };
}
