// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// The answer to phone-signed manifests: for <see cref="PhoneIntakeOutcome.Accepted"/> the counter and hash of the account's
/// newest manifest, for <see cref="PhoneIntakeOutcome.Refused"/> the rule that refused one (a name, never key material).
/// </summary>
public sealed record PhoneIntakeResult(PhoneIntakeOutcome Outcome, long Counter = 0, byte[]? Hash = null, string? Reason = null)
{
    /// <summary>The reason given when an account with server-made keys sends phone-signed manifests.</summary>
    public const string HandoverReason = "Handover";

    public static PhoneIntakeResult Of(PhoneIntakeOutcome outcome) => new(outcome);

    public static PhoneIntakeResult Refused(string reason) => new(PhoneIntakeOutcome.Refused, Reason: reason);

    public override string ToString() => nameof(PhoneIntakeResult);
}
