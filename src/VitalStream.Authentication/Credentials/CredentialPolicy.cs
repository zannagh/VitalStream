// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

/// <summary>Lifetimes and bookkeeping limits of API credentials.</summary>
public static class CredentialPolicy
{
    public const int DefaultLifetimeDays = 90;

    public const int MaxLifetimeDays = 365;

    /// <summary>Networks remembered per credential; the oldest is forgotten first (and noticed again if it comes back).</summary>
    public const int MaxKnownNetworks = 16;

    /// <summary>How stale <c>last_used_at</c> may get before a request writes it again.</summary>
    public static readonly TimeSpan LastUsedResolution = TimeSpan.FromMinutes(1);
}
