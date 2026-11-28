// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>Keys waiting for confirmation, with the session that made them.</summary>
/// <typeparam name="T">The kind of key change.</typeparam>
public sealed record Pending<T>(Guid SessionId, T Keys, DateTimeOffset CreatedAt)
    where T : class, IPendingKeys
{
    public override string ToString() => nameof(Pending<T>);
}
