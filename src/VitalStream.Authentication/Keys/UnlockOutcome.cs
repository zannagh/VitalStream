// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>The result of an unlock with the passphrase.</summary>
public enum UnlockOutcome
{
    /// <summary>The session now holds the keys.</summary>
    Unlocked,

    /// <summary>The passphrase does not open the wrap; counted against the account.</summary>
    WrongPassphrase,

    /// <summary>The account used up its failures for now; nothing was tried.</summary>
    AccountLimited,

    /// <summary>The account has no keys yet.</summary>
    NotSetUp,

    /// <summary>The stored wrap names another pepper or an unknown KDF; only the recovery code can help.</summary>
    WrapUnusable,

    /// <summary>The passphrase opened the root key, but a stored key failed its check against its public key.</summary>
    KeysMismatch,

    /// <summary>The account already has an Argon2id job waiting or running.</summary>
    AccountBusy,

    /// <summary>No Argon2id slot came free within the wait budget.</summary>
    TimedOut,

    /// <summary>The session was locked or signed out while the unlock ran; the keys were dropped.</summary>
    LockedMeanwhile,
}
