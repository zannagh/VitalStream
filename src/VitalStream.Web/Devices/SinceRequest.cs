// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>A point in time from which a device's deletes are restored or its uploads discarded.</summary>
public sealed record SinceRequest(DateTimeOffset Since);
