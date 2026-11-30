// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>A phone the account paired, as the device list shows it.</summary>
public sealed record ExportDevice(Guid Id, string Model, string OsVersion, DateTimeOffset CreatedAt, DateTimeOffset? RevokedAt);
