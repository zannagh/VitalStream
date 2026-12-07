// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A change 2 a test phone signed: the body it sends, the signed bytes, its content, and the seeds of the new identity key
/// and of the phone's upload key (which co-signs a routine rotation), and the recovery code and id whose verifier it stored.
/// </summary>
internal sealed record MovedChange2(
    object Body, byte[] Signed, PhoneManifest Manifest, byte[] IdentitySeed, byte[] UploadSeed, byte[] RecoveryCode, Guid RecoveryId)
{
    public override string ToString() => nameof(MovedChange2);
}
