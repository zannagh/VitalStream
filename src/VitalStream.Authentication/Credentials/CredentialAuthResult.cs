// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>The outcome of checking a presented credential; <see cref="Credential"/> is set unless it was unknown or its row cannot be read.</summary>
public sealed record CredentialAuthResult(CredentialAuthOutcome Outcome, ApiCredential? Credential)
{
    public static readonly CredentialAuthResult Unknown = new(CredentialAuthOutcome.Unknown, null);

    /// <summary>A key whose row is there but cannot be read: refused, like any other invalid key.</summary>
    public static readonly CredentialAuthResult Unreadable = new(CredentialAuthOutcome.Refused, null);

    /// <summary>
    /// Gets the type of what reading the row threw, for the operator's log; set only when the presented secret is the
    /// key's own, so that knowing an id is not enough to make the server log.
    /// </summary>
    public string? RowFault { get; init; }

    public override string ToString() => nameof(CredentialAuthResult);
}
