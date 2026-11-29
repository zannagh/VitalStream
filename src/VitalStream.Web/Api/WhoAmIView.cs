// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Api;

/// <summary>
/// The calling credential: its id, name, scopes and expiry, and the groups whose current key its secret actually opens
/// (normally the same as its <c>read:</c> scopes).
/// </summary>
public sealed record WhoAmIView(Guid CredentialId, string Name, IReadOnlyList<string> Scopes, IReadOnlyList<string> ReadableGroups, DateTimeOffset ExpiresAt);
