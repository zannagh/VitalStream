// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A recovery waiting its 24 hours (docs/phone-keys.md, recovery): the recovery device's change 4 with its seals, as it sent
/// them. The anchor holds the manifest's hash and the time, so a database writer can neither swap it nor shorten the wait.
/// </summary>
public sealed class PhoneRecoveryRow
{
    public Guid UserId { get; set; }

    public Guid DeviceId { get; set; }

    public required byte[] ManifestHash { get; set; }

    /// <summary>Gets or sets the request as the device sent it (JSON): the manifest, the seals and the new recovery.</summary>
    public required byte[] Request { get; set; }

    public DateTimeOffset RequestedAt { get; set; }
}
