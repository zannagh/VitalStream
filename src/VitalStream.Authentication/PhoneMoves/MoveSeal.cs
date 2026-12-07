// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// A private key the phone sealed under its new root key (<c>key-seal</c>): the identity key, a group key or a history key.
/// </summary>
public sealed record MoveSeal(string? Target, long GroupEpoch, byte[]? PublicKey, byte[]? Sealed)
{
    public override string ToString() => nameof(MoveSeal);
}
