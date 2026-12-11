// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;

namespace VitalStream.Web.PhoneSetup;

/// <summary>
/// What the phone sends to finish setup: its genesis manifest, the identity and group keys sealed under its new root key,
/// and the root key sealed under the recovery code with the code's verifier (the same shapes as at the move).
/// </summary>
public sealed record SetupCompleteBody(byte[]? Manifest, IReadOnlyList<MoveSeal>? Seals, MoveRecovery? Recovery)
{
    public override string ToString() => nameof(SetupCompleteBody);
}
