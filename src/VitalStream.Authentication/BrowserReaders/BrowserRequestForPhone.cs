// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// A browser's request as the phone fetches it: <c>state</c> is pending, granted or expired; <c>browser</c> a few fixed words
/// (<see cref="BrowserNames"/>). Times in Unix milliseconds.
/// </summary>
public sealed record BrowserRequestForPhone(
    Guid RequestId,
    string State,
    byte[] PublicKey,
    byte[] SecretHash,
    long CreatedAtMs,
    long ExpiresAtMs,
    string Browser)
{
    public override string ToString() => nameof(BrowserRequestForPhone);
}
