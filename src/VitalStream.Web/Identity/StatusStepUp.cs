// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// What marking a notice read, restoring retired history and cancelling a reset or a deletion ask of the session: a
/// passkey sign-in at most ten minutes old.
/// </summary>
public static class StatusStepUp
{
    public static bool Allows(RequestUser user, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(time);
        return user is { UserId: not null, SessionId: not null } && PasskeyStepUp.IsFresh(user, time.GetUtcNow());
    }
}
