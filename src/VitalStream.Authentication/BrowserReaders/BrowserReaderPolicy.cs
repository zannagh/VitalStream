// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>The limits of browser readers (docs/web-reading.md).</summary>
public static class BrowserReaderPolicy
{
    /// <summary>The one-time secret in the QR: 128 bits.</summary>
    public const int SecretSize = 16;

    /// <summary>Requests an account may have waiting at once.</summary>
    public const int MaxOpenRequests = 5;

    /// <summary>Browser readers an account may have, stopped ones included until the phone removes them.</summary>
    public const int MaxGrants = 32;

    /// <summary>How long the phone has to answer a request.</summary>
    public static readonly TimeSpan RequestLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Browser reader work needs a session whose passkey sign-in is at most this old.</summary>
    public static readonly TimeSpan MaxSignInAge = TimeSpan.FromHours(12);

    /// <summary>Whether a session signed in at <paramref name="signedInAt"/> may still do browser reader work.</summary>
    public static bool IsRecentSignIn(DateTimeOffset? signedInAt, DateTimeOffset now) =>
        signedInAt is { } at && at <= now && now - at < MaxSignInAge;
}
