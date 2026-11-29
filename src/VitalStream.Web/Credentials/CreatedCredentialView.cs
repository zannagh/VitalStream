// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Credentials;

/// <summary>A new credential. <see cref="Credential"/> is shown this once; the server cannot show it again.</summary>
public sealed record CreatedCredentialView(Guid Id, string Credential, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(CreatedCredentialView);
}
