// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// What an API read may use: the authenticated credential, its presented secret (owned and zeroed by the request) and
/// the groups whose newest key that secret was found to open. Reads filter by <see cref="Groups"/> and decrypt with
/// keys the secret opens; the credential's scopes text is never consulted.
/// </summary>
public sealed record ApiReadAccess(ApiCredential Credential, byte[] Secret, IReadOnlyList<TypeGroup> Groups)
{
    public bool CanRead(TypeGroup group) => Groups.Contains(group);

    public override string ToString() => nameof(ApiReadAccess);
}
