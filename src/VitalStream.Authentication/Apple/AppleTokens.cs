// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>What a code exchange returned: the identity token, and the refresh token, kept only to revoke the grant.</summary>
public sealed record AppleTokens(string? IdToken, string? RefreshToken)
{
    public override string ToString() => nameof(AppleTokens);
}
