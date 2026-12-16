// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

public enum UnpairOutcome
{
    Unpaired,

    /// <summary>The device was unpaired before (this may be a repeat of the same request).</summary>
    AlreadyUnpaired,

    /// <summary>The account has no such device.</summary>
    NotFound,

    /// <summary>
    /// A reset or account deletion is pending and this is the last enrolled device. It stays, so the device can still
    /// cancel what someone holding only a sign-in may have started.
    /// </summary>
    LastCanceller,

    /// <summary>
    /// The device is the phone that holds the keys: asked on the web, its unpairing is held 24 hours, during which the
    /// phone may refuse it (<see cref="KeyPhoneUnpairs"/>). Also for a repeat while it waits.
    /// </summary>
    Held,

    /// <summary>
    /// A recovery waits, from this device or (for the phone that holds the keys) at all: the device stays paired; the
    /// recovery is cancelled instead, on the web or by the phone.
    /// </summary>
    RecoveryWaits,

    /// <summary>A held unpairing of another device waits: the device stays paired, one waits at a time.</summary>
    UnpairWaits,
}
