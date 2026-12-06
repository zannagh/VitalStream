// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>The answer to a grant upload; <see cref="Reason"/> is set when it was refused.</summary>
public sealed record BrowserGrantResult(BrowserGrantOutcome Outcome, string? Reason = null)
{
    public static BrowserGrantResult Of(BrowserGrantOutcome outcome) => new(outcome);

    public static BrowserGrantResult Refused(string reason) => new(BrowserGrantOutcome.Refused, reason);

    public override string ToString() => nameof(BrowserGrantResult);
}
