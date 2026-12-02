// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Api;

/// <summary>The group keys a management key may hand out, sealed to the agent's public key. The server cannot open them.</summary>
public sealed record ApiManagementKeys(Guid UserId, Guid CredentialId, int KeyEpoch, IReadOnlyList<AgentWrap> Groups)
{
    public override string ToString() => nameof(ApiManagementKeys);
}
