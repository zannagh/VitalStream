// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Credentials;

/// <summary>
/// A new credential. <see cref="Credential"/> is shown this once; the server cannot show it again. When
/// <see cref="AwaitsPhone"/> is true the account's phone holds the keys: the credential reads nothing until the phone
/// approves it.
/// </summary>
public sealed record CreatedCredentialView(Guid Id, string Credential, DateTimeOffset ExpiresAt, bool AwaitsPhone = false)
{
    public override string ToString() => nameof(CreatedCredentialView);
}
