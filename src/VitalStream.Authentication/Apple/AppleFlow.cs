// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>
/// The state of one web round trip to Apple, sealed into the browser's correlation cookie. Nothing of it is kept on
/// the server except, once used, its id (so it works once).
/// </summary>
/// <param name="Id">Spent at the callback.</param>
/// <param name="Provider">Always <see cref="AppleFlowSealer.ProviderName"/>; checked, so a state sealed for another provider never opens here.</param>
/// <param name="State">The <c>state</c> sent to Apple; the callback's must equal it.</param>
/// <param name="Nonce">The raw nonce; Apple gets its hash (<see cref="AppleFlowSealer.NonceFor"/>).</param>
/// <param name="Intent">Sign-in or link.</param>
/// <param name="UserId">For a link: the account that started it.</param>
/// <param name="SessionHash">For a link: the hash of the session that started it, which must still be live.</param>
/// <param name="PreviousSessionHash">For a sign-in: the hash of the session the browser came with, ended at sign-in.</param>
/// <param name="ExpiresAt">After this, the state is refused.</param>
public sealed record AppleFlow(
    Guid Id,
    string Provider,
    string State,
    string Nonce,
    AppleIntent Intent,
    Guid? UserId,
    byte[]? SessionHash,
    byte[]? PreviousSessionHash,
    DateTimeOffset ExpiresAt);
