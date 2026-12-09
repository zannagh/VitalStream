// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Api;

/// <summary>
/// The group keys a management key may hand out, sealed to the agent's public key. The server cannot open them. When
/// <c>awaitsPhone</c> is true the account's phone holds the keys: <c>groups</c> is empty, a webhook is made with no
/// <c>wraps</c>, and it waits paused until the phone approves it.
/// </summary>
public sealed record ApiManagementKeys(Guid UserId, Guid CredentialId, int KeyEpoch, IReadOnlyList<AgentWrap> Groups, bool AwaitsPhone)
{
    public override string ToString() => nameof(ApiManagementKeys);
}
