// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>What became of a history retirement.</summary>
public enum HistoryOutcome
{
    Retired,

    /// <summary>The account's server holds the keys: there is no phone history to retire.</summary>
    NotPhoneAccount,

    /// <summary>The stored manifest is not the one the anchor vouches for.</summary>
    Unanchored,

    /// <summary>The device is not the phone the manifest pins.</summary>
    NotAllowed,

    /// <summary>The group is not listed at that epoch.</summary>
    StaleEpoch,

    /// <summary>The upload key's signature does not verify, or was not made within five minutes of the server's clock.</summary>
    BadSignature,
}
