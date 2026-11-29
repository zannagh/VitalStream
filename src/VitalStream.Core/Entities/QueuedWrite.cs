// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>A write requested by an API consumer, waiting for the phone to apply it.</summary>
public sealed class QueuedWrite
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid DeviceId { get; set; }

    public Guid CredentialId { get; set; }

    public required string IdempotencyKey { get; set; }

    public WriteOperation Operation { get; set; }

    public required string Type { get; set; }

    public WriteTier Tier { get; set; }

    public ConfirmationMode Confirmation { get; set; }

    public WriteStatus Status { get; set; }

    /// <summary>Encapsulated key of the payload sealed to the device. Opaque here.</summary>
    public required byte[] HpkeEnc { get; set; }

    /// <summary>The sealed payload. Opaque here.</summary>
    public required byte[] PayloadCiphertext { get; set; }

    /// <summary>
    /// Hash of the sealed bytes, never of the plaintext: health values have so little entropy that a hash of the plaintext
    /// could be guessed from a copy of the database.
    /// </summary>
    public required byte[] PayloadHash { get; set; }

    public required byte[] Signature { get; set; }

    /// <summary>
    /// Gets or sets the server's keyed fingerprint of the request (keyed outside the database), so a repeated
    /// idempotency key can be told apart from a different request without storing a guessable hash of the value.
    /// </summary>
    public byte[] RequestMac { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? LeaseExpiresAt { get; set; }

    public DateTimeOffset? AppliedAt { get; set; }

    public Guid? AppliedSampleUuid { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }
}
