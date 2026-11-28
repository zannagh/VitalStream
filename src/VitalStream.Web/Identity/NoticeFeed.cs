// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>The notice feed: the due time of a pending reset (shown as a banner while set), and the notices, newest first.</summary>
public sealed record NoticeFeed(DateTimeOffset? ResetDueAt, IReadOnlyList<NoticeView> Notices);
