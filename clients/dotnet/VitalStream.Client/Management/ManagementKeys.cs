// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Management;

/// <summary>The group keys locked to the agent: <c>GET /api/v1/webhooks/keys</c>.</summary>
public sealed record ManagementKeys(Guid UserId, Guid CredentialId, int KeyEpoch, IReadOnlyList<AgentWrap> Groups, bool AwaitsPhone = false);
