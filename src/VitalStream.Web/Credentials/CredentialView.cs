// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Credentials;

/// <summary>One credential of the account's list; never its secret or key material.</summary>
public sealed record CredentialView(
    Guid Id,
    string Name,
    IReadOnlyList<string> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt,
    IReadOnlyList<string> KnownNetworks,
    DateTimeOffset? RevokedAt,
    bool RevokedAsLeaked);
