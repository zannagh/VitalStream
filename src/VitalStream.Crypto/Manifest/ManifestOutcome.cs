// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Manifest;

/// <summary>What the phone does with a manifest that passed every check.</summary>
public enum ManifestOutcome
{
    /// <summary>Same identity key: store the new pin and continue.</summary>
    Accepted,

    /// <summary>A new identity key cross-signed by the pinned one: store the new pin, tell the user, continue.</summary>
    IdentityRotated,

    /// <summary>
    /// A new identity key cross-signed by the pinned one, but rotated because a key may have leaked. The chain alone
    /// is not enough: stop uploading and store the new pin only after the owner confirms on the device.
    /// </summary>
    NeedsConfirmation,
}
