// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// What a sealed read may use: the reader (an API credential or a browser grant) and the groups it was found to open: for a
/// credential, those whose newest key its secret opens; for a grant, those the vouched manifest lists it for. Reads filter
/// by <see cref="Groups"/>; a credential's scopes text is never consulted.
/// </summary>
public sealed record ApiReadAccess(SealedReader Reader, IReadOnlyList<TypeGroup> Groups)
{
    public static ApiReadAccess For(ApiCredential credential, IReadOnlyList<TypeGroup> groups) => new(SealedReader.Of(credential), groups);

    public bool CanRead(TypeGroup group) => Groups.Contains(group);

    public override string ToString() => nameof(ApiReadAccess);
}
