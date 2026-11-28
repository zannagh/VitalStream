// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>The result of starting a full rotation or a recovery.</summary>
public enum RotationOutcome
{
    /// <summary>The new keys wait for the new recovery code's last group.</summary>
    Prepared,

    /// <summary>The new passphrase is neither zxcvbn score 4 nor the offered phrase; nothing else was tried.</summary>
    TooWeak,

    /// <summary>The recovery code does not open the recovery wrap; counted against the account.</summary>
    WrongCode,

    /// <summary>The account used up its failures for now; nothing was tried.</summary>
    AccountLimited,

    /// <summary>The session does not hold the keys (rotation), or the account has no usable keys or wraps.</summary>
    NoKeys,

    /// <summary>The opened keys failed their check against the stored public keys.</summary>
    KeysMismatch,

    /// <summary>Another live session of the account has a key change waiting.</summary>
    HeldElsewhere,

    AccountBusy,

    TimedOut,
}
