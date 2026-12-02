// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>One delivery: a range of the change feed and how sending it went. Bodies are never stored.</summary>
public sealed class WebhookDelivery
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid WebhookId { get; set; }

    public WebhookEvent Event { get; set; }

    /// <summary>Gets or sets the change number the range starts after.</summary>
    public long AfterSeq { get; set; }

    /// <summary>Gets or sets the last change number of the range.</summary>
    public long ThroughSeq { get; set; }

    /// <summary>Gets or sets a value indicating whether the owner asked for it (a ping or redelivery): tried once, without effect on the hook's progress.</summary>
    public bool Manual { get; set; }

    public WebhookDeliveryStatus Status { get; set; }

    public int Attempts { get; set; }

    /// <summary>Gets or sets the body bytes sent over all attempts, for the account's daily budget.</summary>
    public long SentBytes { get; set; }

    public int? HttpStatus { get; set; }

    /// <summary>Gets or sets a fixed failure word (<c>timeout</c>, <c>address</c>, ...); never text from the receiver.</summary>
    public string? Failure { get; set; }

    public int? DurationMs { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }
}
