// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>A device-requested delete above the cap, waiting for the user to confirm it.</summary>
public sealed class PendingDelete
{
    public Guid DeviceId { get; set; }

    public Guid SampleUuid { get; set; }

    public Guid UserId { get; set; }

    public DateTimeOffset RequestedAt { get; set; }
}
