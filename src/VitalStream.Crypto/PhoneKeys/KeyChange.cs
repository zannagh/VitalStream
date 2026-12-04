// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>How a phone-signed manifest relates to the one before it. The numbers are signed.</summary>
public enum KeyChange
{
    /// <summary>Same identity key and key epoch.</summary>
    None = 0,

    /// <summary>The first manifest of an account whose keys a phone made.</summary>
    Genesis = 1,

    /// <summary>A phone takes over from keys the server made; signed by the old identity key as well.</summary>
    Handover = 2,

    /// <summary>A routine change of every key, signed by the old identity key as well.</summary>
    Rotation = 3,

    /// <summary>A change of every key because one may have leaked, or after recovery.</summary>
    RotationForCause = 4,

    /// <summary>Same content as the manifest before, with a corrected time. Always needs the owner.</summary>
    TimeCorrection = 5,
}
