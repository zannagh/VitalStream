// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A webhook: where to deliver, and how far it got. Its key material is the API credential <see cref="CredentialId"/>,
/// whose scopes are all <c>hook:&lt;group&gt;</c>; that credential never authenticates a request.
/// </summary>
public sealed class Webhook
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>Gets or sets the credential that holds the hook's group key wraps; replaced when the secret is rotated.</summary>
    public Guid CredentialId { get; set; }

    public required string Url { get; set; }

    /// <summary>Gets or sets the signing key, sealed under a key derived from the instance pepper.</summary>
    public required byte[] SealedSigningKey { get; set; }

    /// <summary>Gets or sets the change number the hook started at; nothing at or before it is ever sent, and a resync goes back to it. Under the tag.</summary>
    public long StartSeq { get; set; }

    /// <summary>Gets or sets the change number up to which everything was delivered.</summary>
    public long Cursor { get; set; }

    /// <summary>
    /// Gets or sets the change number up to which stored location and device records were passed over while context data
    /// was off. They are never sent, not after it is on again and not after a resync; their deletions still go.
    /// </summary>
    public long ContextSkippedThrough { get; set; }

    /// <summary>
    /// Gets or sets the change number after which stored visit records (<c>VitalStreamContextVisit</c>) are sent; null
    /// when the owner chose not to get them. Choosing them again sets it to the newest change then, so records passed
    /// over are never sent later.
    /// </summary>
    public long? VisitsAfter { get; set; }

    /// <summary>Gets or sets the same for moves (<c>VitalStreamContextLocation</c>: significant change, region exit, Wi-Fi fix).</summary>
    public long? MovesAfter { get; set; }

    /// <summary>Gets or sets the same for track points (<c>VitalStreamContextTrack</c>); null by default.</summary>
    public long? TracksAfter { get; set; }

    /// <summary>
    /// Gets or sets the same for a workout's start and end (<c>VitalStreamContextWorkout</c>). On for a new hook by
    /// default; null for every hook made before the type existed, whose receivers have not seen it.
    /// </summary>
    public long? WorkoutsAfter { get; set; }

    /// <summary>Gets or sets how many minutes records are collected before a message goes (0 to 30); only with track points.</summary>
    public int CollectMinutes { get; set; }

    /// <summary>Gets or sets when the hook last had nothing left to deliver.</summary>
    public DateTimeOffset CaughtUpAt { get; set; }

    /// <summary>Gets or sets when a worker last turned to the hook; the longest waiting one is next.</summary>
    public DateTimeOffset? LastTurnAt { get; set; }

    public WebhookState State { get; set; }

    public int ConsecutiveFailures { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>Gets or sets until when a worker holds the hook, so it has one delivery at a time.</summary>
    public DateTimeOffset? LeasedUntil { get; set; }

    /// <summary>Gets or sets the management key that made the hook; null when the owner did.</summary>
    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? LastSuccessAt { get; set; }

    /// <summary>Gets or sets when the owner was last told that nothing was delivered for long.</summary>
    public DateTimeOffset? IdleNotifiedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the integrity tag over owner, credential, address and signing key, keyed outside the database.</summary>
    public byte[]? RowMac { get; set; }
}
