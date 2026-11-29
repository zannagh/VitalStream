// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>How a round trip to Apple ended; the page shows it as <c>?apple=</c> in lowercase.</summary>
public enum AppleOutcome
{
    SignedIn,

    Linked,

    /// <summary>The user cancelled at Apple.</summary>
    Cancelled,

    /// <summary>The Apple account is not linked to any account. Nothing is created and no address is matched.</summary>
    NotLinked,

    /// <summary>The link could not be made (the Apple account is linked elsewhere, or this account has another).</summary>
    LinkRefused,

    /// <summary>State, cookie, code or token did not check out, or the session that started a link has ended.</summary>
    Refused,
}
