// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>A move to phone keys the owner started on the web, kept in this server's memory only (one replica).</summary>
public sealed class PendingPhoneMove
{
    public Guid MoveId { get; init; }

    public Guid UserId { get; init; }

    /// <summary>Gets the web session whose unlocked keys are sealed to the phone at the handoff.</summary>
    public Guid SessionId { get; init; }

    /// <summary>Gets the SHA-256 of the one-time move code.</summary>
    public required byte[] CodeHash { get; init; }

    /// <summary>Gets the counter of the server manifest the move starts from, as the anchor bound it.</summary>
    public long OldCounter { get; init; }

    /// <summary>Gets the SHA-256 of that manifest.</summary>
    public required byte[] OldHash { get; init; }

    /// <summary>Gets until when the phone may use the code.</summary>
    public DateTimeOffset CodeExpiresAt { get; init; }

    /// <summary>Gets until when the phone may complete the move.</summary>
    public DateTimeOffset Until { get; init; }

    /// <summary>
    /// Gets or sets how many wrong codes were tried; the move ends at <see cref="PendingPhoneMoves.MaxWrongCodes"/>.
    /// </summary>
    public int WrongCodes { get; set; }

    /// <summary>Gets or sets the phone the keys were sealed to; null before the handoff. The code is then used up.</summary>
    public Guid? HandedOffTo { get; set; }
}
