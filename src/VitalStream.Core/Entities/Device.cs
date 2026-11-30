// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>An enrolled phone and the state of its rotating credential.</summary>
public sealed class Device
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public required string Model { get; set; }

    public required string OsVersion { get; set; }

    /// <summary>Public key that queued write payloads are sealed to.</summary>
    public required byte[] PublicKey { get; set; }

    public required byte[] TokenHash { get; set; }

    public int TokenGeneration { get; set; }

    public byte[]? PendingTokenHash { get; set; }

    public byte[]? RetiredTokenHash { get; set; }

    public DateTimeOffset? PromotedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the device must be confirmed by its owner (on the device) before it may
    /// upload again: set when the account was reset, since the device was paired to keys that no longer exist.
    /// </summary>
    public bool NeedsReconfirm { get; set; }

    /// <summary>
    /// Gets or sets the phone's APNs device token (lowercase hex), for silent hints on instances with APNs enabled; null
    /// when the phone registered none or APNs reported it gone.
    /// </summary>
    public string? PushToken { get; set; }
}
