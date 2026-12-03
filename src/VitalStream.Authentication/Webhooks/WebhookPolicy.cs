// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

public static class WebhookPolicy
{
    /// <summary>The most webhooks an account can have.</summary>
    public const int MaxPerAccount = 10;

    /// <summary>The longest expiry an owner can choose; without one a webhook does not expire.</summary>
    public const int MaxLifetimeDays = 3650;

    public const int MaxUrlLength = 2048;

    /// <summary>The most records one delivery carries.</summary>
    public const int MaxRecords = 200;

    /// <summary>A delivery stops taking records at this much ciphertext; one record always fits.</summary>
    public const int MaxBodyCiphertext = 1024 * 1024;

    /// <summary>The most attempts of all an account's webhooks together within a minute.</summary>
    public const int AccountAttemptsPerMinute = 60;

    /// <summary>The most body bytes of all an account's webhooks together within a day.</summary>
    public const long AccountDailyBytes = 1024L * 1024 * 1024;

    /// <summary>The most pings and redeliveries an account may ask for within a minute.</summary>
    public const int AccountManualPerMinute = 10;

    /// <summary>The most new secrets of one webhook within a day.</summary>
    public const int RotationsPerDay = 10;

    /// <summary>The most webhooks made and new secrets of an account within a day.</summary>
    public const int IssuesPerDay = 50;

    /// <summary>This many failed attempts in a row pause the webhook.</summary>
    public const int MaxConsecutiveFailures = 10;

    /// <summary>The longest one attempt may take, from looking up the name to the answer's headers.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>How long a worker holds a webhook; far longer than an attempt, so a crash frees it.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    /// <summary>A webhook without a successful delivery for this long gets a notice, and again after as long.</summary>
    public static readonly TimeSpan IdleNotice = TimeSpan.FromDays(90);

    /// <summary>The expiry of a webhook that does not expire.</summary>
    public static readonly DateTimeOffset NoExpiry = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>How long a worker stays with one account in a round.</summary>
    public static readonly TimeSpan AccountTurn = TimeSpan.FromSeconds(30);

    /// <summary>A webhook behind for this long may have missed deletions, whose markers are purged; a resync follows.</summary>
    public static readonly TimeSpan ResyncAfter = Uploads.DeletedSamplePurge.TombstoneLifetime - TimeSpan.FromDays(1);

    public static readonly TimeSpan LogRetention = TimeSpan.FromDays(7);

    /// <summary>The wait after the given number of failed attempts in a row: 30 s, doubling, at most an hour.</summary>
    public static TimeSpan Backoff(int failures) =>
        TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Clamp(failures - 1, 0, 10))));
}
