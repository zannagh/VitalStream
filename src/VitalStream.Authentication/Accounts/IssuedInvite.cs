// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>A new invite code, shown to its issuer once.</summary>
public sealed record IssuedInvite(string Code, DateTimeOffset ExpiresAt);
