// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Api;

/// <summary>The body of <c>GET /api/v1/sync-status</c>.</summary>
internal sealed record SyncStatus(IReadOnlyList<GroupStatus> Groups);
