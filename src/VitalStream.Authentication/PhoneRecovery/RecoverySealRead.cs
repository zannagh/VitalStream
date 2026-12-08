// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// What a device may read of the recovery seal: <see cref="View"/>, or nothing because there is none (404) or because the
/// device is neither the account's recovery device nor its pinned phone (<see cref="Forbidden"/>, 403).
/// </summary>
public sealed record RecoverySealRead(RecoverySealView? View, bool Forbidden)
{
    public static readonly RecoverySealRead None = new(null, Forbidden: false);

    public override string ToString() => nameof(RecoverySealRead);
}
