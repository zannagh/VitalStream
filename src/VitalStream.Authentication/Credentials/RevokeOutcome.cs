// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

public enum RevokeOutcome
{
    /// <summary>Revoked now or before.</summary>
    Revoked,

    /// <summary>No such credential in this account.</summary>
    NotFound,

    /// <summary>
    /// What was found is revoked, but the rows do not say whether that is all, so this is no success. A webhook's row is
    /// removed all the same, and a notice records it.
    /// </summary>
    Unclear,

    /// <summary>A leak that would need new group keys, which only the account's phone can make.</summary>
    PhoneKeys,
}
