// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// A removal from the pinned phone: the device that asked, when it signed, and its upload key's signature
/// (<see cref="VitalStream.Crypto.PhoneKeys.PasskeyRemovalSignature"/>).
/// </summary>
public sealed record PhoneRemoval(Guid DeviceId, long AtMs, byte[]? Signature)
{
    public override string ToString() => nameof(PhoneRemoval);
}
