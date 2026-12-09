// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Api;

/// <summary>
/// The calling credential: its id, name, scopes and expiry, the groups whose current key its secret actually opens
/// (normally the same as its <c>read:</c> scopes), and the account it belongs to, whose id a write client's signature covers.
/// </summary>
public sealed record WhoAmIView(Guid CredentialId, string Name, IReadOnlyList<string> Scopes, IReadOnlyList<string> ReadableGroups, DateTimeOffset ExpiresAt, Guid UserId);
