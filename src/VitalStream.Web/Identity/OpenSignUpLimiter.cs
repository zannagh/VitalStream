// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Threading.RateLimiting;

namespace VitalStream.Web.Identity;

/// <summary>
/// An instance-wide cap on uninvited sign-ups, on top of the per-client limit: many addresses together cannot create
/// accounts faster than this.
/// </summary>
public sealed class OpenSignUpLimiter : IDisposable
{
    public const int PerHour = 50;

    public RateLimiter Limiter { get; } = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
    {
        PermitLimit = PerHour,
        Window = TimeSpan.FromHours(1),
        QueueLimit = 0,
    });

    public void Dispose() => Limiter.Dispose();
}
