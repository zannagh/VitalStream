// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Passkeys;

/// <summary>What removing a passkey came to.</summary>
public enum PasskeyRemoval
{
    Removed,

    /// <summary>Not one of the account's working passkeys.</summary>
    NotFound,

    /// <summary>The account's last working passkey: removing it would lock the owner out.</summary>
    LastOne,

    /// <summary>The account's keys are on its phone: only the pinned phone removes passkeys (from the web: refused).</summary>
    PhoneDecides,
}
