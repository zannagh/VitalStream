// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>A credential's grant that passed every check: the reader its wraps are served to, and the groups it covers.</summary>
public sealed record CredentialGrantInForce(SealedReader Reader, IReadOnlyList<TypeGroup> Groups)
{
    public override string ToString() => nameof(CredentialGrantInForce);
}
