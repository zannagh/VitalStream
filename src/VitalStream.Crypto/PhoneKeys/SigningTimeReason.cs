// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>Why the owner is asked whether the phone's date is right.</summary>
public enum SigningTimeReason
{
    /// <summary>There is no earlier manifest to compare with.</summary>
    NoLast,

    /// <summary>The last manifest is more than 30 days old.</summary>
    LongAgo,

    /// <summary>The server gave no usable time.</summary>
    ServerMissing,

    /// <summary>The server's time differs by more than 10 minutes.</summary>
    ServerDiffers,
}
