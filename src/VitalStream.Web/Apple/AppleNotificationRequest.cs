// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Apple;

/// <summary>A server-to-server notification as Apple posts it.</summary>
public sealed record AppleNotificationRequest(string? Payload);
