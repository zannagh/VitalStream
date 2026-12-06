// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>Where a browser's approval request stands.</summary>
public enum BrowserRequestState
{
    /// <summary>No such request for this account.</summary>
    Unknown,

    /// <summary>Waiting for the phone.</summary>
    Pending,

    /// <summary>The phone answered with a grant.</summary>
    Granted,

    /// <summary>The phone did not answer in time.</summary>
    Expired,
}
