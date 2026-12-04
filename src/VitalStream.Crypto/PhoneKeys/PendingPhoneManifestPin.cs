// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The pin of a change the owner must confirm. It does not expose the pin, so it cannot be stored by accident: only
/// <see cref="ConfirmedByOwner"/> releases it.
/// </summary>
public sealed class PendingPhoneManifestPin
{
    private readonly PhoneManifestPin pin;

    internal PendingPhoneManifestPin(PhoneManifestPin pin) => this.pin = pin;

    public byte[] IdentityFingerprint() => SigningKeys.Fingerprint(SigningKeys.PhoneIdentityRole, pin.IdentityPublicKey);

    public PhoneManifestPin ConfirmedByOwner() => pin;

    public override string ToString() => nameof(PendingPhoneManifestPin);
}
