// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>What a step of a move gives back: the outcome, a refusal's reason, and the step's own result.</summary>
public sealed record PhoneMoveResult(PhoneMoveOutcome Outcome, string? Reason = null, object? Value = null)
{
    public static PhoneMoveResult Of(PhoneMoveOutcome outcome) => new(outcome);

    public static PhoneMoveResult Refused(string reason) => new(PhoneMoveOutcome.Refused, reason);

    public override string ToString() => nameof(PhoneMoveResult);
}
