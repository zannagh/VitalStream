// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>One management key of the list; never its secret. State: active, expired, revoked, stopped or tampered.</summary>
public sealed record ManagementKeyView(
    Guid Id,
    string Name,
    IReadOnlyList<string> Scopes,
    string State,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt)
{
    public override string ToString() => nameof(ManagementKeyView);
}
