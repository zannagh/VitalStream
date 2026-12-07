// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>The limits of a recovery device (docs/phone-keys.md, recovery).</summary>
public static class RecoveryDevicePolicy
{
    /// <summary>How long a recovery device may sign in after it was added.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>How recent the passkey sign-in that adds one, or freezes the phone keys, must be.</summary>
    public static readonly TimeSpan FreshSignIn = TimeSpan.FromMinutes(10);

    /// <summary>How long a freeze lasts.</summary>
    public static readonly TimeSpan Freeze = TimeSpan.FromHours(72);

    /// <summary>Whether a session signed in at <paramref name="signedInAt"/> is fresh enough.</summary>
    public static bool IsFresh(DateTimeOffset? signedInAt, DateTimeOffset now) =>
        signedInAt is { } at && at <= now && now - at <= FreshSignIn;
}
