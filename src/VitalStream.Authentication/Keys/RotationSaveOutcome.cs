// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>Whether a rotation or recovery was saved.</summary>
public enum RotationSaveOutcome
{
    /// <summary>Saved (or saved before, by an attempt whose reply was lost).</summary>
    Saved,

    /// <summary>The keys changed since the rotation was made; nothing was saved.</summary>
    KeysChanged,

    /// <summary>The account's phone holds the keys now; server keys are never made or restored for it.</summary>
    MovedToPhone,
}
