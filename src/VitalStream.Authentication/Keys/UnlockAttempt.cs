// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Keys;

/// <summary>The Argon2id part of an unlock: its outcome, the opened keys, and a stronger wrap to store if one is due.</summary>
internal sealed record UnlockAttempt(UnlockOutcome Outcome, UnlockedKeys? Keys = null, KeyWrap? Rewrap = null)
{
    public override string ToString() => nameof(UnlockAttempt);
}
