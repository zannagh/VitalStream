// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>One notice of the feed: the kind of event, the group, device or credential it concerns if any, when, and whether it was read.</summary>
public sealed record NoticeView(Guid Id, string Kind, string? Group, NoticeDevice? Device, NoticeCredential? Credential, DateTimeOffset CreatedAt, bool Read);
