// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Apple;

/// <summary>The app's identity token from Apple, and the handle of the nonce it was requested with.</summary>
public sealed record AppleAppSignInRequest(string? IdentityToken, string? Handle);
