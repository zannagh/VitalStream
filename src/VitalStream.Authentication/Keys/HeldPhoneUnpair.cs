// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// An unpairing of the phone that holds the keys, asked on the web and waiting its 24 hours, as the anchor file holds it:
/// the phone and when it was asked.
/// </summary>
public sealed record HeldPhoneUnpair(Guid DeviceId, DateTimeOffset RequestedAt)
{
    public override string ToString() => nameof(HeldPhoneUnpair);
}
