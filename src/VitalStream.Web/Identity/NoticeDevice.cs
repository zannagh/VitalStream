// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>The device a notice is about, as far as a feed shows it: the phone's own model text (encode it) and when it enrolled.</summary>
public sealed record NoticeDevice(string Model, DateTimeOffset EnrolledAt);
