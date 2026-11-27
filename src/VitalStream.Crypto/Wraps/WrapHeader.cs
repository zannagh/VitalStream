// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Wraps;

/// <summary>The row a key wrap belongs to: unwrapping it under any other user, wrap id or key epoch fails.</summary>
/// <param name="UserId">Owner of the wrap.</param>
/// <param name="WrapId">The wrap's own id (<c>key_wraps.id</c>).</param>
/// <param name="KeyEpoch">The user's key epoch the wrapped key belongs to.</param>
public sealed record WrapHeader(Guid UserId, Guid WrapId, long KeyEpoch)
{
    public override string ToString() => nameof(WrapHeader);
}
