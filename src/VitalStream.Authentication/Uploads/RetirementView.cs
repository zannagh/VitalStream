// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>A history retirement as the owner sees it: what it deleted, until when it can be restored, and whether it was.</summary>
public sealed record RetirementView(Guid Id, string Group, int Retired, DateTimeOffset RetiredAt, DateTimeOffset RestorableUntil, DateTimeOffset? RestoredAt)
{
    public override string ToString() => nameof(RetirementView);
}
