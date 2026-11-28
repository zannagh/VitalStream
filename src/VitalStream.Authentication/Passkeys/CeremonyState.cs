// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Passkeys;

/// <summary>Everything a ceremony needs at its finish, as sealed into the handle the browser holds.</summary>
public sealed record CeremonyState(
    CeremonyKind Kind,
    Guid Id,
    string Binding,
    DateTimeOffset ExpiresAt,
    string OptionsJson,
    Guid UserId,
    string? Name,
    TokenPurpose? Grant,
    byte[]? GrantHash);
