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
}
