// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>What the phone does before it signs.</summary>
public enum SigningTimeResult
{
    /// <summary>Sign.</summary>
    Sign,

    /// <summary>Ask the owner first.</summary>
    Ask,

    /// <summary>The last manifest is future-dated: only a time correction may follow.</summary>
    Repair,

    /// <summary>The phone's clock cannot be used.</summary>
    Unusable,
}
