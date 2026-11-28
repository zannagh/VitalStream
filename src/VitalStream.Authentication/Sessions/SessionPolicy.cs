// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Sessions;

/// <summary>How long a session lives and what its cookie is called.</summary>
public static class SessionPolicy
{
    /// <summary>
    /// The <c>__Host-</c> prefix makes the browser refuse the cookie unless it is Secure, has path <c>/</c> and no domain,
    /// so a sibling subdomain can neither set nor overwrite it (session fixation).
    /// </summary>
    public const string CookieName = "__Host-vs_session";

    /// <summary>256 bits.</summary>
    public const int TokenBytes = 32;

    /// <summary>Live sessions an account may have; a new sign-in beyond this ends the oldest.</summary>
    public const int MaxPerUser = 20;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(60);

    /// <summary>The last-seen time is written at most this often, so the idle limit may run over by up to this much.</summary>
    public static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);
}
