// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>What an app nonce handle seals (see <see cref="AppleAppNonces"/>).</summary>
public sealed record AppleAppNonce(Guid Id, string Nonce, DateTimeOffset ExpiresAt);
