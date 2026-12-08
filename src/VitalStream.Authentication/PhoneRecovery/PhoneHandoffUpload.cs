// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary><c>POST /sync/v1/handoff</c>: the new phone (the account's recovery device) and the keys sealed to its QR code's key.</summary>
public sealed record PhoneHandoffUpload(Guid ToDeviceId, byte[]? Enc, byte[]? Ciphertext)
{
    public override string ToString() => nameof(PhoneHandoffUpload);
}
