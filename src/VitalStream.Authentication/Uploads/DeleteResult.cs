// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Authentication.Uploads;

/// <summary>What a device's delete request did.</summary>
/// <param name="Deleted">Tombstoned now; undoable for <see cref="DeviceDeletes.UndoWindow"/>.</param>
/// <param name="Pending">Over the device's cap: waiting for the owner to confirm.</param>
/// <param name="Ignored">Not this device's upload, unknown, or already deleted or pending.</param>
/// <param name="Busy">Nothing was done: the account lock was not granted in time. Never sent to the phone.</param>
public sealed record DeleteResult(int Deleted, int Pending, int Ignored, [property: JsonIgnore] bool Busy = false)
{
    public static readonly DeleteResult NotNow = new(0, 0, 0, Busy: true);
}
