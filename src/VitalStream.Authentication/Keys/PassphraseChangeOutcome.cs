// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>The result of a passphrase change.</summary>
public enum PassphraseChangeOutcome
{
    Changed,

    /// <summary>The new passphrase is neither zxcvbn score 4 nor the generated phrase offered to the account.</summary>
    TooWeak,

    /// <summary>The session does not hold the keys (any more), or the account's keys changed meanwhile.</summary>
    NotUnlocked,

    AccountBusy,

    TimedOut,
}
