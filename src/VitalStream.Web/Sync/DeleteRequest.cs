// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>Sample UUIDs HealthKit deleted on the phone, at most 500 per request.</summary>
public sealed record DeleteRequest(IReadOnlyList<Guid>? Uuids);
