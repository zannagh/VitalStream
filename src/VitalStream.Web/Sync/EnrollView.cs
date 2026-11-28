// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>The new device's id, which goes into its credential <c>vsd_&lt;id&gt;_&lt;secret&gt;</c>.</summary>
public sealed record EnrollView(Guid DeviceId, DateTimeOffset ExpiresAt);
