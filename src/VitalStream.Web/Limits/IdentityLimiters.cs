// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Limits;

/// <summary>The per-client limits of sign-in, held in this process (the instance runs as one replica).</summary>
public sealed class IdentityLimiters(TimeProvider time)
{
    /// <summary>Requests per client and minute to <c>/auth</c>, except reads with a valid session.</summary>
    public const int AuthRequestsPerMinute = 30;

    /// <summary>
    /// Requests per client and minute that carry a session cookie, counted before the cookie is looked up, so that
    /// random cookies cannot turn into unlimited database reads.
    /// </summary>
    public const int SessionLookupsPerMinute = 300;

    /// <summary>Client keys each limiter tracks at most.</summary>
    public const int MaxClients = 50_000;

    public ClientLimiter Auth { get; } = new(AuthRequestsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    public ClientLimiter SessionLookups { get; } = new(SessionLookupsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);
}
