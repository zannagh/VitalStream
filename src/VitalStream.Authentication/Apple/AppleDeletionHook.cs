// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Accounts;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Revokes the account's Apple grant when the account is deleted. The kept refresh token goes to Apple's revoke endpoint
/// before the deletion's transaction opens; once Apple accepts, the token is forgotten. If Apple refuses or cannot be
/// reached, the deletion goes ahead anyway (the data must go) and the token stays as a pending revocation, tried again
/// with growing pauses (<see cref="FirstPause"/>, doubling, at most <see cref="MaxPause"/>) for up to
/// <see cref="GiveUpAfter"/>, then forgotten. Nothing is logged that names the account.
/// </summary>
public sealed partial class AppleDeletionHook(AppleRefreshTokens refreshTokens, AppleTokenClient client, ILogger<AppleDeletionHook> logger) : IAccountDeletionHook
{
    public const string Category = "VitalStream.Authentication.Apple.AppleDeletionHook";

    public static readonly TimeSpan FirstPause = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan MaxPause = TimeSpan.FromHours(12);

    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(7);

    public async Task BeforeDeleteAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await RevokeAsync(userId, cancellationToken))
        {
            LogRevoked();
        }
    }

    public void AfterDelete(Guid userId, DateTimeOffset now) => refreshTokens.MarkRevokePending(userId, now, now + FirstPause);

    public async Task RetryAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var (userId, since, attempts, next) in refreshTokens.PendingRevokes())
        {
            if (since + GiveUpAfter <= now)
            {
                refreshTokens.Forget(userId);
                LogGaveUp();
            }
            else if (next <= now)
            {
                if (await RevokeAsync(userId, cancellationToken))
                {
                    LogRevoked();
                }
                else
                {
                    refreshTokens.Reschedule(userId, attempts + 1, now + Pause(attempts + 1));
                }
            }
        }
    }

    // FirstPause, doubled per failed attempt, at most MaxPause.
    private static TimeSpan Pause(int attempts) =>
        TimeSpan.FromTicks(Math.Min(MaxPause.Ticks, FirstPause.Ticks << Math.Min(attempts, 16)));

    // True when Apple accepted; the token is then forgotten. False (logged) when it did not; no token is false, quietly.
    private async Task<bool> RevokeAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (refreshTokens.Open(userId) is not { } token)
        {
            return false;
        }

        if (!await client.RevokeAsync(token, cancellationToken))
        {
            LogRevokeFailed();
            return false;
        }

        refreshTokens.Forget(userId);
        return true;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "The Apple grant of a deleted account was revoked")]
    private partial void LogRevoked();

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Revoking the Apple grant of a deleted account failed; it is tried again later")]
    private partial void LogRevokeFailed();

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Gave up revoking the Apple grant of a deleted account after seven days")]
    private partial void LogGaveUp();
}
