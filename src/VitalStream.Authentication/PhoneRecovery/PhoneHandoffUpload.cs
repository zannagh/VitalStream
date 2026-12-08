// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// <c>POST /sync/v1/handoff</c>: the handoff's id, the new phone (the account's recovery device) and its upload key from its
/// QR code, the keys sealed to that code's key, and the pinned upload key's signature over all of it at <see cref="AtMs"/>.
/// </summary>
public sealed record PhoneHandoffUpload(
    Guid HandoffId, Guid ToDeviceId, byte[]? ToUploadKey, byte[]? Enc, byte[]? Ciphertext, long AtMs, byte[]? Signature)
{
    public override string ToString() => nameof(PhoneHandoffUpload);
}
