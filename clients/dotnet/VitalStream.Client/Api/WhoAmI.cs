// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Api;

/// <summary>The credential the client uses, and the account it belongs to: <c>GET /api/v1/me</c>.</summary>
public sealed record WhoAmI(Guid CredentialId, string Name, IReadOnlyList<string> Scopes, IReadOnlyList<string> ReadableGroups, DateTimeOffset ExpiresAt, Guid UserId);
