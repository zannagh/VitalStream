// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Sessions;

/// <summary>Issues, resumes and revokes server-side sessions.</summary>
public sealed class SessionStore(BoundContextFactory contexts, TokenHashes hashes, SessionIntegrity integrity, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>A new session for <paramref name="userId"/>, not yet saved: the caller adds it to its own transaction.</summary>
    public IssuedSession Create(Guid userId, SignInMethod method = SignInMethod.Unknown, Guid? passkeyId = null)
    {
        var token = SecretTokens.New(SessionPolicy.TokenBytes);
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var session = new Session
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IdHash = hashes.Session(token),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + SessionPolicy.Lifetime,
            Method = method,
            PasskeyId = passkeyId,
        };
        session.RowMac = integrity.Tag(session);
        return new IssuedSession(session, token);
    }

    /// <summary>
    /// Signs <paramref name="userId"/> in: a fresh session, never the one the browser came with, which is ended (so a
    /// planted cookie cannot become a signed-in session). Beyond <see cref="SessionPolicy.MaxPerUser"/> sessions, the
    /// oldest are ended.
    /// </summary>
    public async Task<IssuedSession> RotateAsync(
        Guid userId, string? presentedToken, SignInMethod method, Guid? passkeyId, CancellationToken cancellationToken)
    {
        await EndAsync(presentedToken, cancellationToken);
        var issued = Create(userId, method, passkeyId);
        await using var context = contexts.For(userId);
        context.Sessions.Add(issued.Session);
        await context.SaveChangesAsync(cancellationToken);
        var newest = context.Sessions
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .Take(SessionPolicy.MaxPerUser)
            .Select(s => s.Id);
        await context.Sessions.Where(s => !newest.Contains(s.Id)).ExecuteDeleteAsync(cancellationToken);
        return issued;
    }

    /// <summary>
    /// The live session behind a cookie value, or null. An expired or idle session is deleted. Looking the hash up is
    /// a read across users, since nobody is signed in yet.
    /// </summary>
    public async Task<Session?> ResumeAsync(string token, CancellationToken cancellationToken)
    {
        if (!SecretTokens.IsPlausible(token))
        {
            return null;
        }

        var hash = hashes.Session(token);
        await using var context = contexts.For(null);
        var sessions = context.Sessions.IgnoreQueryFilters();
        var session = await sessions.AsNoTracking().SingleOrDefaultAsync(s => s.IdHash == hash, cancellationToken);

        // Whose session and how old come from the row; a row moved to another account or made younger fails its tag.
        // A session of a deleted account, or one a removed passkey signed in (its rows put back from a backup), is no session.
        if (session is null || !integrity.Verify(session) || anchors.IsDeleted(session.UserId)
            || (session.PasskeyId is { } passkeyId && anchors.IsPasskeyRemoved(session.UserId, passkeyId)))
        {
            return null;
        }

        var now = time.GetUtcNow();
        if (now >= session.ExpiresAt || now >= session.LastSeenAt + SessionPolicy.IdleTimeout)
        {
            await sessions.Where(s => s.Id == session.Id).ExecuteDeleteAsync(cancellationToken);
            return null;
        }

        if (now - session.LastSeenAt >= SessionPolicy.TouchInterval)
        {
            await sessions.Where(s => s.Id == session.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastSeenAt, now), cancellationToken);
        }

        return session;
    }

    /// <summary>
    /// Ends the session behind a cookie value, whoever it belongs to: whoever holds the cookie may end it. Used at
    /// sign-out, and at sign-in for the session the browser came with.
    /// </summary>
    public async Task EndAsync(string? token, CancellationToken cancellationToken)
    {
        if (!SecretTokens.IsPlausible(token))
        {
            return;
        }

        var hash = hashes.Session(token);
        await using var context = contexts.For(null);
        await context.Sessions.IgnoreQueryFilters().Where(s => s.IdHash == hash).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Ends the session whose token hashes to <paramref name="hash"/>, whoever it belongs to. For callbacks that cannot
    /// see the session cookie (Apple's cross-site form post): the hash was taken from the cookie when the flow started.
    /// </summary>
    public async Task EndHashAsync(byte[]? hash, CancellationToken cancellationToken)
    {
        if (hash is not { Length: > 0 })
        {
            return;
        }

        await using var context = contexts.For(null);
        await context.Sessions.IgnoreQueryFilters().Where(s => s.IdHash == hash).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>Whether <paramref name="userId"/> still has the live (unexpired, not idle) session that hashes to <paramref name="hash"/>.</summary>
    public async Task<bool> IsLiveAsync(Guid userId, byte[] hash, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var idleSince = now - SessionPolicy.IdleTimeout;
        await using var context = contexts.For(userId);
        return await context.Sessions.AnyAsync(s => s.IdHash == hash && s.ExpiresAt > now && s.LastSeenAt > idleSince, cancellationToken);
    }

    /// <summary>Ends one of <paramref name="userId"/>'s sessions. False if that user has no such session.</summary>
    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var deleted = await context.Sessions.Where(s => s.Id == sessionId).ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    /// <summary>The user's live sessions, newest first.</summary>
    public async Task<List<Session>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var idleSince = now - SessionPolicy.IdleTimeout;
        await using var context = contexts.For(userId);
        return await context.Sessions.AsNoTracking()
            .Where(s => s.ExpiresAt > now && s.LastSeenAt > idleSince)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(cancellationToken);
    }
}
