// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

public enum RevokeOutcome
{
    /// <summary>Revoked now or before; as leaked, every group it could read was rotated.</summary>
    Revoked,

    /// <summary>No such credential in this account.</summary>
    NotFound,

    /// <summary>Revoked, but a group could not be rotated (the session's keys are locked or stale); asking again retries.</summary>
    RotationFailed,

    /// <summary>
    /// What was found is revoked, but the rows do not say whether that is all, so this is no success. A webhook's row is
    /// removed all the same, and a notice records it.
    /// </summary>
    Unclear,

    /// <summary>On a phone-keyed account: revoking this as leaked would rotate groups, which only the phone can.</summary>
    PhoneKeys,
}
