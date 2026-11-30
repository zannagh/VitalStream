// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Leave, after a reset was carried out, to anchor one new identity key without a cross-signature: bound to that reset
/// (<paramref name="ResetRequestedAt"/>, its recorded request), usable until <paramref name="ExpiresAt"/>, and dropped
/// the moment any manifest with a new identity key becomes the committed one, whichever path promotes it.
/// </summary>
public sealed record NewIdentityAllowance(DateTimeOffset ResetRequestedAt, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(NewIdentityAllowance);
}
