// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

public enum UploadOutcome
{
    /// <summary>Stored now, or an identical retry of a stored batch; the result is the same either way.</summary>
    Stored,

    /// <summary>The batch id was used before for different content.</summary>
    HashMismatch,

    /// <summary>The key or group epoch is not the current one: the phone must fetch the manifest again.</summary>
    StaleKeys,

    /// <summary>The device is unpaired or waits for its owner's confirmation after a reset.</summary>
    NotAllowed,

    /// <summary>The stored manifest is older than the anchor: the database was rolled back, nothing is accepted.</summary>
    Unanchored,

    /// <summary>The device or the account used up what it may upload in 24 hours; the batch may be sent again later.</summary>
    OverDailyBudget,

    /// <summary>The account stores as much as it may; nothing more is accepted until data is deleted and purged.</summary>
    StorageFull,

    /// <summary>Another upload or delete of the account held its lock too long; the batch may be sent again shortly.</summary>
    Busy,

    /// <summary>The batch is of the location or device group and the owner has not turned context data on (or turned it off).</summary>
    ContextOff,

    /// <summary>
    /// The batch holds hourly summaries (<c>VitalStreamSummary…</c>) for an account whose phone does not hold its keys: those
    /// accounts keep exactly the records they had, and their server charts long ranges itself.
    /// </summary>
    SummariesRefused,
}
