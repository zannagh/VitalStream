// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

/// <summary>One group key epoch, sealed by an agent to a webhook's receiver (<see cref="VitalStream.Crypto.Wraps.ReceiverWraps"/>).</summary>
public sealed record AgentWrap(Guid WrapId, string? Group, int GroupEpoch, byte[]? Enc, byte[]? Ciphertext)
{
    public override string ToString() => nameof(AgentWrap);
}
