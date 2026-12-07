// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>The result of confirming a rotation's new recovery code.</summary>
public enum KeyConfirmOutcome
{
    /// <summary>The new keys are saved and the session holds them.</summary>
    Saved,

    /// <summary>
    /// The new keys are saved, but the session was locked or signed out meanwhile and does not hold them; it must
    /// unlock (with the new passphrase) again.
    /// </summary>
    SavedSessionLocked,

    /// <summary>The last group did not match; the rotation still waits.</summary>
    TryAgain,

    /// <summary>Nothing waits for this session (any more): start again.</summary>
    StartAgain,

    /// <summary>The account's keys changed since the rotation was made; it was not saved.</summary>
    KeysChanged,

    /// <summary>The account's phone holds the keys now; the rotation or recovery was not saved, and never will be.</summary>
    MovedToPhone,
}
