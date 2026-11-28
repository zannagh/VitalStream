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
}
