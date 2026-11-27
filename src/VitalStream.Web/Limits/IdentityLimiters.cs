// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Limits;

/// <summary>The per-client limits of sign-in, held in this process (the instance runs as one replica).</summary>
public sealed class IdentityLimiters(TimeProvider time)
{
    /// <summary>Requests per client and minute to <c>/auth</c>, except reads with a valid session.</summary>
    public const int AuthRequestsPerMinute = 30;

    /// <summary>
    /// Session cookies per client and minute that named no live session. Checked before the cookie is looked up, so
    /// random cookies cannot turn into unlimited database reads; valid sessions are never charged.
    /// </summary>
    public const int SessionLookupsPerMinute = 300;

    /// <summary>Sign-up starts per client and hour, invited or not.</summary>
    public const int SignUpsPerHour = 10;

    /// <summary>Client keys each limiter tracks at most.</summary>
    public const int MaxClients = 50_000;

    public ClientLimiter Auth { get; } = new(AuthRequestsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    public ClientLimiter SignUps { get; } = new(SignUpsPerHour, TimeSpan.FromHours(1), MaxClients, time);

    public ClientLimiter SessionLookups { get; } = new(SessionLookupsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);
}
