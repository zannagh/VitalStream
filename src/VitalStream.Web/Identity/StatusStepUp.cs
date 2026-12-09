// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// What marking a notice read and cancelling a reset or a deletion ask of the session: an unlocked session, or, on an
/// account whose phone holds the keys (no passphrase to unlock with), a passkey sign-in at most ten minutes old.
/// </summary>
public static class StatusStepUp
{
    public static async Task<bool> AllowsAsync(RequestUser user, KeyVault vault, PhoneKeyedAccount phoneKeyed, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(phoneKeyed);
        ArgumentNullException.ThrowIfNull(time);
        return user is { UserId: { } userId, SessionId: { } sessionId }
            && (vault.IsUnlocked(sessionId, userId) || (await phoneKeyed.IsAsync() && PasskeyStepUp.IsFresh(user, time.GetUtcNow())));
    }
}
