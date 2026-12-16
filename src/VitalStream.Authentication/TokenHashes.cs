// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication;

/// <summary>
/// Hashes the random tokens from <see cref="SecretTokens"/> for storage and lookup, keyed with the instance pepper
/// (<see cref="TokenHash"/>): sessions, setup and recovery codes, invite codes and the setup token. A database writer cannot store a
/// row that a token of their choosing would match. Replacing the pepper ends every session and voids every unused code.
/// </summary>
public sealed class TokenHashes(InstanceKeys instance)
{
    /// <summary>The stored hash of a session id.</summary>
    public byte[] Session(string token) => TokenHash.Compute(instance.Pepper, TokenHash.SessionPurpose, token);

    /// <summary>The stored hash of a setup token, invite code, or a phone's setup or recovery code.</summary>
    public byte[] Code(string token) => TokenHash.Compute(instance.Pepper, TokenHash.CodePurpose, token);

    public override string ToString() => nameof(TokenHashes);
}
