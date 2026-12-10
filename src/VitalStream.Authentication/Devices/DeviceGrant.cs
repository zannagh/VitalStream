// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

/// <summary>One paired phone as the device grant file records it: its account, the SHA-256 of its key, and whether a reset suspended it.</summary>
public sealed class DeviceGrant
{
    public Guid UserId { get; set; }

    public byte[] KeyHash { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether a reset suspended it until its owner confirms the phone again.</summary>
    public bool Suspended { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the suspension is an unpairing held back only because the phone is the
    /// last canceller of a pending reset: confirming the phone never lifts it, the phone may sign in for nothing but
    /// cancelling the reset, and the grant is withdrawn when the unpairing proceeds or the reset ends.
    /// </summary>
    public bool UnpairPending { get; set; }

    /// <summary>Gets or sets when the phone was recorded, so the sweep leaves an enrollment that is still committing alone.</summary>
    public DateTimeOffset GrantedAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this is a recovery device (docs/phone-keys.md, recovery): it may read the
    /// manifest chain and the recovery seal and nothing else, and nothing is ever sealed to it.
    /// </summary>
    public bool Recovery { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this is the phone that enrolled with a setup code (docs/phone-keys.md,
    /// setup): until its first manifest is stored it may use <c>/sync/v1/setup/*</c>, read the phone manifest and notices,
    /// and nothing else, and nothing is sealed to it.
    /// </summary>
    public bool SetupPhone { get; set; }

    /// <summary>Gets or sets the SHA-256 of the APNs token the phone itself registered; null when it registered none.</summary>
    public byte[]? PushTokenHash { get; set; }
}
