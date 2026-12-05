// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Records;

/// <summary>What became of a record when it was opened.</summary>
public enum RecordStatus
{
    /// <summary>The payload opened and verified.</summary>
    Opened,

    /// <summary>The sample was deleted; remove it by its uuid.</summary>
    Deleted,

    /// <summary>A stored record without ciphertext: too large for the API, or its stored keys are damaged.</summary>
    Unavailable,

    /// <summary>The payload did not verify, or claims a type or key it may not have. Treat it as not genuine.</summary>
    Refused,
}
