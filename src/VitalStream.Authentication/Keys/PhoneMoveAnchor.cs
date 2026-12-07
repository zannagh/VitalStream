// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// A move to phone keys the owner started through this server, bound to the server manifest committed at that moment, and,
/// once the phone's change 2 is proposed, that proposal. Only this proposal can become the account's first phone head
/// from server keys.
/// </summary>
public sealed class PhoneMoveAnchor
{
    public Guid MoveId { get; set; }

    /// <summary>Gets or sets the counter of the committed server manifest the move starts from.</summary>
    public long Counter { get; set; }

    /// <summary>Gets or sets the SHA-256 of that manifest.</summary>
    public byte[] Hash { get; set; } = [];

    /// <summary>Gets or sets until when the move may be completed.</summary>
    public DateTimeOffset Until { get; set; }

    /// <summary>Gets or sets the phone's change 2 proposed for the move; null before.</summary>
    public PhoneAnchor? Proposed { get; set; }

    /// <summary>Gets or sets when the change 2 was proposed.</summary>
    public DateTimeOffset? ProposedAt { get; set; }
}
