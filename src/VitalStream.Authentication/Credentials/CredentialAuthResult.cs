// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>The outcome of checking a presented credential; <see cref="Credential"/> is set unless it was unknown.</summary>
public sealed record CredentialAuthResult(CredentialAuthOutcome Outcome, ApiCredential? Credential)
{
    public static readonly CredentialAuthResult Unknown = new(CredentialAuthOutcome.Unknown, null);

    public override string ToString() => nameof(CredentialAuthResult);
}
