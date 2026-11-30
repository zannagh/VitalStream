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

    /// <summary>Gets or sets, once the account is deleted but Apple has not yet accepted the revocation, since when.</summary>
    public DateTimeOffset? RevokePendingSince { get; set; }

    /// <summary>Gets or sets when the next revocation attempt is due.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>Gets or sets how many revocation attempts failed after the deletion.</summary>
    public int Attempts { get; set; }
}
