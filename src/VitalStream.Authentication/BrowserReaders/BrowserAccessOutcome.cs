// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>Whether a sealed read may go on for a browser reader, and if not, why (each maps to one answer).</summary>
public enum BrowserAccessOutcome
{
    /// <summary>The grant is in force; the result holds what reads may use.</summary>
    Granted,

    /// <summary>The account's phone does not hold its keys.</summary>
    NotPhoneAccount,

    /// <summary>The account has no such browser reader, or the request's MAC does not verify under its key.</summary>
    Unknown,

    /// <summary>Stopped from the web, expired, no longer listed by the newest manifest, or not verifying against it.</summary>
    NotInForce,

    /// <summary>The anchor does not vouch for the stored manifest and pin.</summary>
    Unavailable,
}
