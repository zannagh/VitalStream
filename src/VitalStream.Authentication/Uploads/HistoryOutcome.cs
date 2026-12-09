// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>What became of a history request.</summary>
public enum HistoryOutcome
{
    Done,

    /// <summary>The account's server holds the keys: there is no phone history.</summary>
    NotPhoneAccount,

    /// <summary>The stored manifest is not the one the anchor vouches for.</summary>
    Unanchored,

    /// <summary>The device is not the phone the manifest pins.</summary>
    NotAllowed,

    /// <summary>The group is not listed at that epoch, or the key epoch is not the manifest's.</summary>
    StaleEpoch,

    /// <summary>The count or the newest change number is no longer what the phone signed.</summary>
    Changed,

    /// <summary>The retirement id was taken before.</summary>
    Used,

    /// <summary>The upload key's signature does not verify, or was not made within five minutes of the server's clock.</summary>
    BadSignature,

    /// <summary>No such retirement on the account.</summary>
    NotFound,

    /// <summary>The retirement is older than the undo window.</summary>
    Expired,

    /// <summary>Some of its samples were purged already: nothing is brought back, so no half is restored.</summary>
    Purged,

    /// <summary>It was restored before.</summary>
    AlreadyRestored,
}
