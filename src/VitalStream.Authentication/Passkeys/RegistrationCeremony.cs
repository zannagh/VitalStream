// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// A passkey registration for a new account. <paramref name="Grant"/> says what allows the account to be created: the
/// setup token or an invite code (by hash, redeemed only when the ceremony finishes), or null for open sign-up.
/// </summary>
public sealed record RegistrationCeremony(
    CredentialCreateOptions Options,
    Guid UserId,
    string Name,
    TokenPurpose? Grant,
    byte[]? GrantHash);
