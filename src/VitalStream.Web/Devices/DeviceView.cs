// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>A device as the web UI lists it. Model and OS version are the phone's own words: show them encoded.</summary>
public sealed record DeviceView(
    Guid Id,
    string Model,
    string OsVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? UnpairedAt,
    bool NeedsConfirmation);
