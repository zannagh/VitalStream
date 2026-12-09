// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client;

/// <summary>How the clients retry a 429. Nothing else is retried; a 401 never is.</summary>
public sealed class VitalStreamClientOptions
{
    /// <summary>The most retries a client makes.</summary>
    public const int RetryLimit = 10;

    /// <summary>The longest wait a client accepts in its options.</summary>
    public static readonly TimeSpan DelayLimit = TimeSpan.FromHours(1);

    private int maxRetries = 4;
    private TimeSpan firstRetryDelay = TimeSpan.FromSeconds(2);
    private TimeSpan maxRetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets how often a 429 is retried before it is thrown, 0 to <see cref="RetryLimit"/>.</summary>
    public int MaxRetries
    {
        get => maxRetries;
        set => maxRetries = value is >= 0 and <= RetryLimit ? value : throw new ArgumentOutOfRangeException(nameof(value), $"0 to {RetryLimit} retries.");
    }

    /// <summary>Gets or sets the first wait when the answer names none; it doubles each time. Positive, at most an hour.</summary>
    public TimeSpan FirstRetryDelay
    {
        get => firstRetryDelay;
        set => firstRetryDelay = Positive(value);
    }

    /// <summary>Gets or sets the longest wait, also for a longer Retry-After. Positive, at most an hour.</summary>
    public TimeSpan MaxRetryDelay
    {
        get => maxRetryDelay;
        set => maxRetryDelay = Positive(value);
    }

    /// <summary>
    /// Gets or sets the write client's signing key. On an account whose keys are on the owner's phone every write must be
    /// signed with it; the client then signs each write and deletion itself.
    /// </summary>
    public Writes.ClientSigningKey? SigningKey { get; set; }

    /// <summary>Gets or sets the clock a signature is dated by; tests replace it.</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>Gets or sets how the client waits; tests replace it.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Sleep { get; set; } = Task.Delay;

    /// <summary>The wait before retry <paramref name="attempt"/> (from 0): the server's value or the doubled one, at most <see cref="MaxRetryDelay"/>.</summary>
    internal TimeSpan DelayFor(int attempt, TimeSpan? retryAfter)
    {
        var grown = firstRetryDelay.Ticks * Math.Pow(2, attempt);
        var ticks = retryAfter is { } named ? Math.Max(named.Ticks, 0) : grown;
        return TimeSpan.FromTicks((long)Math.Min(ticks, maxRetryDelay.Ticks));
    }

    private static TimeSpan Positive(TimeSpan value) =>
        value > TimeSpan.Zero && value <= DelayLimit ? value : throw new ArgumentOutOfRangeException(nameof(value), "A delay is positive and at most an hour.");
}
