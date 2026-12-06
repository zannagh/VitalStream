// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

public enum BrowserStopOutcome
{
    /// <summary>Stopped now, or before.</summary>
    Stopped,

    /// <summary>The account has no such browser reader.</summary>
    NotFound,

    /// <summary>The account's phone does not hold its keys.</summary>
    NotPhoneAccount,
}
