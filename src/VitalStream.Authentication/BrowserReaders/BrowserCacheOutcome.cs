// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>What setting a browser reader's sealed cache did.</summary>
public enum BrowserCacheOutcome
{
    /// <summary>The setting is now as asked.</summary>
    Set,

    /// <summary>The account's phone does not hold its keys.</summary>
    NotPhoneAccount,

    /// <summary>No such reader, or it was stopped.</summary>
    NotFound,
}
