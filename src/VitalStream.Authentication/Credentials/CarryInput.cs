// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>What a full rotation reads to carry credentials along: the account's live credentials and all its key wraps.</summary>
public sealed record CarryInput(IReadOnlyList<ApiCredential> Credentials, IReadOnlyList<KeyWrap> Wraps, CredentialIntegrity Integrity)
{
    public override string ToString() => nameof(CarryInput);
}
