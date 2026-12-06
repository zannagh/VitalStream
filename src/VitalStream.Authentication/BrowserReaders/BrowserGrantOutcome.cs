// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

public enum BrowserGrantOutcome
{
    /// <summary>Stored, or the same grant was stored before.</summary>
    Accepted,

    /// <summary>A field is missing or has the wrong size.</summary>
    BadRequest,

    /// <summary>A rule refused it; the result names which.</summary>
    Refused,

    /// <summary>The account's phone does not hold its keys.</summary>
    NotPhoneAccount,

    /// <summary>The anchor does not vouch for the stored manifest and pin.</summary>
    Unavailable,
}
