// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>
/// The notice feed: the due times of a pending reset, of a requested account deletion and of a held unpairing of the phone
/// that holds the keys (each shown as a banner while set), and the notices, newest first. A device sees the held
/// unpairing only when it is the phone concerned.
/// </summary>
public sealed record NoticeFeed(
    DateTimeOffset? ResetDueAt, IReadOnlyList<NoticeView> Notices, DateTimeOffset? DeletionDueAt = null, DateTimeOffset? PhoneUnpairDueAt = null);
