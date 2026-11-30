// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Writes;

/// <summary>Limits of the write queue.</summary>
public static class WritePolicy
{
    /// <summary>Queued writes per credential and rolling day, counted in the database.</summary>
    public const int WritesPerDay = 2000;

    /// <summary>Writes of one credential that may wait for the phone at once, so a consumer cannot bury its owner in prompts.</summary>
    public const int MaxPending = 50;

    /// <summary>Restricted-type writes of one credential that may wait at once; each one asks the owner on the phone.</summary>
    public const int MaxPendingRestricted = 5;

    /// <summary>Longest idempotency key, in characters.</summary>
    public const int MaxIdempotencyKeyLength = 64;

    /// <summary>How long a phone may still apply a queued write.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    /// <summary>How far back a written sample may start.</summary>
    public static readonly TimeSpan MaxPast = TimeSpan.FromDays(30);

    /// <summary>How far ahead a written sample may start or end.</summary>
    public static readonly TimeSpan MaxFuture = TimeSpan.FromDays(1);

    /// <summary>Whether <paramref name="key"/> is 1 to 64 characters of letters, digits and <c>-_.:</c>.</summary>
    public static bool IsIdempotencyKey(string? key) =>
        key is { Length: > 0 and <= MaxIdempotencyKeyLength } && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
}
