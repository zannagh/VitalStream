// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

public enum BrowserRequestOutcome
{
    Created,

    /// <summary>The public key is not an acceptable X25519 key, or the secret hash has the wrong size.</summary>
    BadRequest,

    /// <summary>The account's phone does not hold its keys.</summary>
    NotPhoneAccount,

    /// <summary>The account already has <see cref="BrowserReaderPolicy.MaxOpenRequests"/> requests waiting.</summary>
    TooMany,
}
