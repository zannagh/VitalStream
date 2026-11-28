// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>A setup waiting for confirmation: the session that started it, and the name and consent version it was started with.</summary>
public sealed record PendingSetup(Guid SessionId, PreparedSetup Setup, string Name, string ConsentVersion, DateTimeOffset CreatedAt)
{
    public override string ToString() => nameof(PendingSetup);
}
