// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>An account's sealed Apple refresh token, bound to the link it came with (see <see cref="AppleRefreshTokens"/>).</summary>
public sealed class AppleRefreshEntry
{
    public Guid LinkId { get; set; }

    public string Subject { get; set; } = string.Empty;

    public byte[] Nonce { get; set; } = [];

    public byte[] Ciphertext { get; set; } = [];

    public DateTimeOffset StoredAt { get; set; }
}
