// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>Why a read of a range left older samples out.</summary>
public enum SampleRangeStop
{
    /// <summary>Nothing was left out: every sample of the range was read.</summary>
    None,

    /// <summary>The row limit.</summary>
    Rows,

    /// <summary>The ciphertext limit.</summary>
    Bytes,

    /// <summary>The reading time.</summary>
    Time,
}
