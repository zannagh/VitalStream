// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

public sealed record RecoveryResult(RecoveryOutcome Outcome, DateTimeOffset DueAt = default, string? Reason = null)
{
    public static RecoveryResult Refused(string reason) => new(RecoveryOutcome.Refused, Reason: reason);

    public override string ToString() => nameof(RecoveryResult);
}
