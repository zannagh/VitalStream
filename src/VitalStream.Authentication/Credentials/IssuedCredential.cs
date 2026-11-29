// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

/// <summary>A credential just made. <see cref="Token"/> is shown once and never stored or logged.</summary>
public sealed record IssuedCredential(Guid Id, string Token, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(IssuedCredential);
}
