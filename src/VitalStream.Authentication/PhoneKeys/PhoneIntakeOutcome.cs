// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>What became of phone-signed manifests the phone sent.</summary>
public enum PhoneIntakeOutcome
{
    /// <summary>Stored, or already stored: the account's newest manifest is the one named.</summary>
    Accepted,

    /// <summary>The account's keys are not held by its phone.</summary>
    NotPhoneAccount,

    /// <summary>No manifest, or more than one request may carry.</summary>
    BadRequest,

    /// <summary>A manifest broke a rule; the reason names it.</summary>
    Refused,

    /// <summary>More new manifests than the account may add in a day.</summary>
    TooMany,

    /// <summary>The anchor does not vouch for what the database holds, or the anchor file cannot be relied on.</summary>
    Unavailable,
}
