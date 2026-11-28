// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Sessions;

/// <summary>Whether a session still exists and is neither past its end nor idle.</summary>
public static class SessionLiveness
{
    /// <summary>Reads through <paramref name="context"/>, so it sees only sessions of the account the context is bound to.</summary>
    public static Task<bool> IsLiveAsync(VitalStreamDbContext context, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var idleSince = now - SessionPolicy.IdleTimeout;
        return context.Sessions.AnyAsync(s => s.Id == sessionId && s.ExpiresAt > now && s.LastSeenAt > idleSince, cancellationToken);
    }
}
