// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Accounts;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Revokes the account's Apple grant when the account is deleted: the kept refresh token goes to Apple's revoke
/// endpoint, and is forgotten once the deletion committed. A failed revocation does not hold the deletion up (the data
/// must go); it is logged without identifiers, and the owner can still remove the app under their Apple ID settings.
/// </summary>
public sealed partial class AppleDeletionHook(AppleRefreshTokens refreshTokens, AppleTokenClient client, ILogger<AppleDeletionHook> logger) : IAccountDeletionHook
{
    public const string Category = "VitalStream.Authentication.Apple.AppleDeletionHook";

    public async Task BeforeDeleteAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (refreshTokens.Open(userId) is not { } token)
        {
            return;
        }

        if (await client.RevokeAsync(token, cancellationToken))
        {
            LogRevoked();
        }
        else
        {
            LogRevokeFailed();
        }
    }

    public void AfterDelete(Guid userId) => refreshTokens.Forget(userId);

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "The Apple grant of a deleted account was revoked")]
    private partial void LogRevoked();

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Revoking the Apple grant of a deleted account failed; the account is deleted anyway")]
    private partial void LogRevokeFailed();
}
