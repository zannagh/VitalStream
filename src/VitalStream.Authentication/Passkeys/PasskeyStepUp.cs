// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// What adding or removing a passkey asks of the session: a passkey sign-in (not Apple, not a session from before the
/// method was recorded) at most ten minutes old.
/// </summary>
public static class PasskeyStepUp
{
    public static bool IsFresh(RequestUser user, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.SignedInWith == SignInMethod.Passkey && RecoveryDevicePolicy.IsFresh(user.SignedInAt, now);
    }
}
