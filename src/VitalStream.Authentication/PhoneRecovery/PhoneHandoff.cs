// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The pinned phone's keys for a new phone, sealed (HPKE) to the one-time key the new phone showed in its QR code, bound
/// to the secret in that code: the server only passes them on and can open nothing. The new phone's device id and upload
/// key come from that QR code too; the change 3 that follows must name this handoff and that upload key.
/// </summary>
public sealed record PhoneHandoff(Guid HandoffId, Guid ToDeviceId, byte[] ToUploadKey, byte[] Enc, byte[] Ciphertext, DateTimeOffset Until)
{
    public override string ToString() => nameof(PhoneHandoff);
}
