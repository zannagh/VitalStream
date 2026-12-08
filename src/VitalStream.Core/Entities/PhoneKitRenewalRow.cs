// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A new kit waiting its 24 hours (docs/phone-keys.md, a new kit): the pinned phone's change 4 with its seals, sent without
/// proof of the current recovery code. The anchor holds the request's hash and the time, so a database writer can neither
/// swap it nor shorten the wait.
/// </summary>
public sealed class PhoneKitRenewalRow
{
    public Guid UserId { get; set; }

    public Guid DeviceId { get; set; }

    public required byte[] ManifestHash { get; set; }

    /// <summary>Gets or sets the request as the phone sent it (JSON): the manifest, the seals and the new recovery.</summary>
    public required byte[] Request { get; set; }

    public DateTimeOffset RequestedAt { get; set; }
}
