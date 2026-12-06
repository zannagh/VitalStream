// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>Why a browser grant was refused, in the order the checks run (shared vector vs1/browser-grant.json).</summary>
public enum BrowserGrantRefusal
{
    /// <summary>The encoding, label, kind, access or a field rule is wrong.</summary>
    Malformed,

    UnknownVersion,

    /// <summary>The grant names another account.</summary>
    OtherAccount,

    /// <summary>The account's identity key did not sign it.</summary>
    BadSignature,

    /// <summary>It ends at or before its start, or runs longer than 90 days.</summary>
    BadLifetime,

    /// <summary>It was signed more than a day ahead of the verifier's clock.</summary>
    ClockAhead,

    /// <summary>Its end has come.</summary>
    Expired,
}
