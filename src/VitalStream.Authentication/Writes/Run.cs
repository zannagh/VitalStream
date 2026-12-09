// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>One attempt to queue a write: who asks, its idempotency key and request tag, its tier when known, the client's signature, and its type (null for a deletion).</summary>
internal sealed record Run(ApiCredential Credential, string Key, byte[] Mac, WriteTier? Tier, ClientSigned? Signed, string? Type)
{
    public override string ToString() => nameof(Run);
}
