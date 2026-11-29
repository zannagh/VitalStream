// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

public enum CredentialAuthOutcome
{
    /// <summary>Malformed, or names no credential.</summary>
    Unknown,

    /// <summary>Names a credential, but the secret is wrong or the credential is revoked or expired.</summary>
    Refused,

    Accepted,
}
