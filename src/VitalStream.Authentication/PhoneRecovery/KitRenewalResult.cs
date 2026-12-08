// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>What a new kit came to: taken (or refused) by the intake, or waiting until <see cref="DueAt"/>.</summary>
public sealed record KitRenewalResult(PhoneIntakeResult Result, DateTimeOffset? DueAt = null)
{
    public override string ToString() => nameof(KitRenewalResult);
}
