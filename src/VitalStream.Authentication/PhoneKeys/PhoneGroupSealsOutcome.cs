// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>What became of the seals of groups the phone is about to add (<see cref="PhoneGroupSeals"/>).</summary>
public enum PhoneGroupSealsOutcome
{
    /// <summary>Stored, replacing earlier unlisted seals of the same groups.</summary>
    Stored,

    /// <summary>No seals, too many, two for one group, or one that is not a group key's 80-byte seal.</summary>
    BadRequest,

    /// <summary>The account's keys are not held by its phone.</summary>
    NotPhoneAccount,

    /// <summary>Another device than the pinned phone sent them.</summary>
    Forbidden,

    /// <summary>A seal names a group the pin lists, or an epoch or key the next manifest could not list.</summary>
    Refused,

    /// <summary>The anchor does not vouch for the stored manifest, or there is none yet.</summary>
    Unavailable,
}
