// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>One entry of an account's notice feed. It holds no client text, only the kind of event and when it happened.</summary>
public sealed class Notice
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public NoticeKind Kind { get; set; }

    /// <summary>The group a <see cref="NoticeKind.GroupRotated"/> notice is about; null otherwise.</summary>
    public TypeGroup? Group { get; set; }

    /// <summary>The device a device notice is about; null otherwise. Feeds show only its model and enrollment date.</summary>
    public Guid? DeviceId { get; set; }

    /// <summary>The API credential a credential notice is about; null otherwise.</summary>
    public Guid? CredentialId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}
