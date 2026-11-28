// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>
/// What the QR code holds (as this JSON) and what the phone pins: the server's URL, the single-use code, its expiry, and
/// the fingerprints of the account's identity key and the instance's queue-signing key as lowercase hex.
/// </summary>
public sealed record PairingOffer(
    string ServerUrl,
    string Code,
    DateTimeOffset ExpiresAt,
    string IdentityKeyFingerprint,
    string QueueSigningKeyFingerprint)
{
    public override string ToString() => nameof(PairingOffer);
}
